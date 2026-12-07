import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpError, HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Subject, firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';
import { Alert, Quote, RecentPrice, RecentQuotes, SourceStatus } from './models';

/** "reconnecting" covers every automatic retry after a failure: an API that is down or restarting. */
export type LinkState = 'idle' | 'connecting' | 'connected' | 'reconnecting';

const RECENT_PER_ASSET = 30;

/** 0 s, 1 s, 2 s, 4 s... up to 15 s, so the page comes back soon after the API does. */
const retryDelay = (attempt: number) => Math.min(15_000, attempt === 0 ? 0 : 1000 * 2 ** (attempt - 1));

// The hub refuses a request without a valid session with 401; anything else is the API being unreachable.
const unauthorized = (err: unknown) => err instanceof HttpError && err.statusCode === 401;

const newer = (current: { timestamp: string } | undefined, next: { timestamp: string }) =>
  !current || new Date(next.timestamp).getTime() >= new Date(current.timestamp).getTime();

/**
 * The SignalR link to /hubs/market: live prices and source status of the user's assets, and the user's own alerts.
 * The browser never talks to Pulsar; the API relays what matters to this user.
 */
@Injectable({ providedIn: 'root' })
export class MarketService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private connection?: HubConnection;
  private retryTimer?: ReturnType<typeof setTimeout>;
  private failedStarts = 0;

  readonly state = signal<LinkState>('idle');
  readonly quotes = signal<Record<string, Quote>>({});
  readonly statuses = signal<Record<string, SourceStatus>>({});
  readonly recent = signal<Record<string, RecentPrice[]>>({});
  readonly failing = computed(() => Object.values(this.statuses()).filter((s) => s.status === 'failing'));

  /** A new alert of this user. */
  readonly alerts$ = new Subject<Alert>();
  /** The connection is (again) receiving every event: reload the starting data now so nothing is missed. */
  readonly ready$ = new Subject<void>();

  async start(): Promise<void> {
    if (this.connection) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/market')
      // Forever, waiting longer each time.
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: (ctx) => {
          this.checkSession(ctx.retryReason);
          return retryDelay(ctx.previousRetryCount);
        },
      })
      .configureLogging(LogLevel.Warning)
      .build();

    connection.on('price', (q: Quote) => this.observeQuote(q));
    connection.on('systemStatus', (s: SourceStatus) => this.observeStatus(s));
    connection.on('alert', (a: Alert) => this.alerts$.next(a));
    connection.on('ready', () => {
      this.loadSnapshot().catch(() => undefined);
      this.ready$.next();
    });
    connection.onreconnecting(() => this.state.set('reconnecting'));
    connection.onreconnected(() => this.state.set('connected'));
    // Closed for good, e.g. the server shut down cleanly: keep trying on our own.
    connection.onclose(() => {
      if (this.connection !== connection) return;
      this.state.set('reconnecting');
      this.scheduleRetry();
    });

    this.connection = connection;
    await this.connect();
  }

  /** When the signed-in area closes (session expired): the next start begins from a clean state. */
  async stop(): Promise<void> {
    const connection = this.connection;
    this.connection = undefined;
    clearTimeout(this.retryTimer);
    this.failedStarts = 0;
    this.state.set('idle');
    this.quotes.set({});
    this.statuses.set({});
    this.recent.set({});
    await connection?.stop();
  }

  /** Latest price and recent prices of every monitored asset; also after a subscription change. */
  async loadSnapshot(): Promise<void> {
    const [latest, recent] = await Promise.all([
      firstValueFrom(this.http.get<Quote[]>('/api/quotes/latest')),
      firstValueFrom(this.http.get<RecentQuotes[]>('/api/quotes/recent')),
    ]);
    this.quotes.update((current) => {
      const next = { ...current };
      for (const q of latest) if (newer(next[q.asset], q)) next[q.asset] = q;
      return next;
    });
    this.recent.update((current) => {
      const next = { ...current };
      for (const r of recent) next[r.asset] = mergePrices(r.prices, current[r.asset] ?? []);
      return next;
    });
  }

  private async connect(): Promise<void> {
    const connection = this.connection;
    if (!connection || connection.state !== HubConnectionState.Disconnected) return;
    if (this.state() === 'idle') this.state.set('connecting');
    try {
      await connection.start();
      if (this.connection !== connection) return;
      this.failedStarts = 0;
      this.state.set('connected');
    } catch (err) {
      if (this.connection !== connection) return;
      this.state.set('reconnecting');
      this.checkSession(err);
      this.scheduleRetry();
    }
  }

  private scheduleRetry(): void {
    clearTimeout(this.retryTimer);
    this.retryTimer = setTimeout(() => void this.connect(), retryDelay(++this.failedStarts));
  }

  /** On a 401 the session may be over: AuthService asks /api/auth/me and, if so, the shell goes to sign-in. */
  private checkSession(err: unknown): void {
    if (unauthorized(err)) void this.auth.refresh();
  }

  private observeQuote(q: Quote): void {
    if (!newer(this.quotes()[q.asset], q)) return;
    this.quotes.update((all) => ({ ...all, [q.asset]: q }));
    this.recent.update((all) => ({ ...all, [q.asset]: mergePrices(all[q.asset] ?? [], [q]) }));
  }

  private observeStatus(s: SourceStatus): void {
    if (!newer(this.statuses()[s.asset], s)) return;
    this.statuses.update((all) => {
      const next = { ...all };
      if (s.status === 'stopped') delete next[s.asset];
      else next[s.asset] = s;
      return next;
    });
  }
}

/** Both lists, without repeats, in time order, the newest RECENT_PER_ASSET kept. */
function mergePrices(a: RecentPrice[], b: RecentPrice[]): RecentPrice[] {
  const byTime = new Map<string, RecentPrice>();
  for (const p of [...a, ...b]) byTime.set(p.timestamp, { price: p.price, timestamp: p.timestamp });
  return [...byTime.values()]
    .sort((x, y) => new Date(x.timestamp).getTime() - new Date(y.timestamp).getTime())
    .slice(-RECENT_PER_ASSET);
}
