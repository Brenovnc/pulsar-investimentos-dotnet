import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { describeAlert } from './format';
import { MarketService } from './market.service';
import { Alert, AlertPage } from './models';

const RECENT_COUNT = 8;

/** The newest alerts of the dashboard, kept current by SignalR. The history page reads pages on its own. */
@Injectable({ providedIn: 'root' })
export class AlertsService {
  private readonly http = inject(HttpClient);

  readonly recent = signal<Alert[]>([]);
  readonly total = signal(0);
  readonly loaded = signal(false);
  /** Ids that arrived live in the last seconds, highlighted in the list. */
  readonly fresh = signal<ReadonlySet<string>>(new Set());
  /** Text for the screen-reader live region. */
  readonly announcement = signal('');
  /** All of the user's unread alerts, not only the ones listed: loaded with the list, then kept by events. */
  readonly unread = signal(0);

  constructor() {
    const market = inject(MarketService);
    market.ready$.subscribe(() => {
      this.loadRecent().catch(() => undefined);
      this.loadUnread().catch(() => undefined);
    });
    market.alerts$.subscribe((a) => this.arrived(a));
  }

  page(page: number, pageSize: number, subscriptionId?: string): Promise<AlertPage> {
    const params: Record<string, string | number> = { page, pageSize };
    if (subscriptionId) params['subscriptionId'] = subscriptionId;
    return firstValueFrom(this.http.get<AlertPage>('/api/alerts', { params }));
  }

  async loadRecent(): Promise<void> {
    try {
      const page = await this.page(1, RECENT_COUNT);
      this.recent.set(page.items);
      this.total.set(page.total);
    } finally {
      this.loaded.set(true);
    }
  }

  async loadUnread(): Promise<void> {
    this.unread.set((await firstValueFrom(this.http.get<{ count: number }>('/api/alerts/unread-count'))).count);
  }

  async markRead(alert: Alert): Promise<Alert> {
    await firstValueFrom(this.http.post(`/api/alerts/${encodeURIComponent(alert.id)}/read`, null));
    // The listed copy may be read already (marked on the other page): only a change of state moves the counter.
    const wasUnread = !alert.readAt && !this.recent().find((a) => a.id === alert.id)?.readAt;
    const read = { ...alert, readAt: alert.readAt ?? new Date().toISOString() } as Alert;
    this.recent.update((list) => list.map((a) => (a.id === alert.id ? read : a)));
    if (wasUnread) this.unread.update((n) => Math.max(0, n - 1));
    return read;
  }

  private arrived(alert: Alert): void {
    if (this.recent().some((a) => a.id === alert.id)) return;
    this.recent.update((list) => [alert, ...list].slice(0, RECENT_COUNT));
    this.total.update((n) => n + 1);
    if (!alert.readAt) this.unread.update((n) => n + 1);
    this.announcement.set(`Novo alerta: ${describeAlert(alert).title}.`);
    this.fresh.update((ids) => new Set([...ids, alert.id]));
    setTimeout(() => this.fresh.update((ids) => new Set([...ids].filter((id) => id !== alert.id))), 10_000);
  }
}
