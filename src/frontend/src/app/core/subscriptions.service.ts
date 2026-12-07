import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from './config.service';
import { MarketService } from './market.service';
import { PatternKind, PatternSubscription, PriceRule, PriceSubscription } from './models';

export interface NewPriceSubscription {
  asset: string;
  rule: PriceRule;
  targetPrice: number;
}

export interface NewPatternSubscription {
  asset: string;
  pattern: PatternKind;
  count?: number;
  pct?: number;
  windowSecs?: number;
}

/** How much of a per-user limit is in use, e.g. "7 de 10 alvos". */
export interface Usage {
  used: number;
  limit: number;
  full: boolean;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionsService {
  private readonly http = inject(HttpClient);
  private readonly market = inject(MarketService);
  private readonly config = inject(ConfigService);

  readonly price = signal<PriceSubscription[]>([]);
  readonly pattern = signal<PatternSubscription[]>([]);
  readonly loaded = signal(false);
  readonly loadFailed = signal(false);

  /** Every asset the user monitors, sorted. */
  readonly assets = computed(() =>
    [...new Set([...this.price().map((s) => s.asset), ...this.pattern().map((s) => s.asset)])].sort(),
  );

  /** Null while the limits are unknown (the API did not answer /api/config). */
  readonly priceUsage = computed(() => this.usage(this.price().length, this.config.limits()?.priceSubscriptions));
  readonly patternUsage = computed(() => this.usage(this.pattern().length, this.config.limits()?.patternSubscriptions));

  constructor() {
    // The API was down when the page opened: load as soon as the live connection is back.
    this.market.ready$.subscribe(() => {
      if (this.loadFailed()) void this.load();
    });
  }

  async load(): Promise<void> {
    try {
      const [price, pattern] = await Promise.all([
        firstValueFrom(this.http.get<PriceSubscription[]>('/api/subscriptions/price')),
        firstValueFrom(this.http.get<PatternSubscription[]>('/api/subscriptions/pattern')),
      ]);
      this.price.set(price);
      this.pattern.set(pattern);
      this.loadFailed.set(false);
    } catch {
      this.loadFailed.set(true);
    } finally {
      this.loaded.set(true);
    }
  }

  async createPrice(req: NewPriceSubscription): Promise<PriceSubscription> {
    const created = await this.create<PriceSubscription>('/api/subscriptions/price', req);
    this.price.update((list) => [...list, created]);
    this.afterChange();
    return created;
  }

  async createPattern(req: NewPatternSubscription): Promise<PatternSubscription> {
    const created = await this.create<PatternSubscription>('/api/subscriptions/pattern', req);
    this.pattern.update((list) => [...list, created]);
    this.afterChange();
    return created;
  }

  async removePrice(id: string): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/subscriptions/price/${id}`));
    this.price.update((list) => list.filter((s) => s.id !== id));
  }

  async removePattern(id: string): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/subscriptions/pattern/${id}`));
    this.pattern.update((list) => list.filter((s) => s.id !== id));
  }

  private usage(used: number, limit: number | undefined): Usage | null {
    return limit === undefined ? null : { used, limit, full: used >= limit };
  }

  // A 409 (limit reached) means the lists on screen were out of date, for instance after creating from another tab.
  private async create<T>(url: string, body: object): Promise<T> {
    try {
      return await firstValueFrom(this.http.post<T>(url, body));
    } catch (err) {
      if (err instanceof HttpErrorResponse && err.status === 409) await this.load();
      throw err;
    }
  }

  // The API already moved the live connection into the new asset's group; this fetches its latest known price.
  private afterChange(): void {
    this.market.loadSnapshot().catch(() => undefined);
  }
}
