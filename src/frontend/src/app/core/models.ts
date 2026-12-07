// Shapes of the API (HTTP and SignalR use the same camelCase JSON).

export type PriceRule = 'gte' | 'lte';
export type PatternKind = 'consecutive_drops' | 'consecutive_rises' | 'percent_drop';
export type EmailFrequency = 'immediate' | 'hourly' | 'daily';
export type SourceState = 'starting' | 'ok' | 'failing' | 'market_closed' | 'stopped';

export interface Me {
  id: string;
  email: string;
  emailConfirmed: boolean;
}

export interface PriceSubscription {
  id: string;
  asset: string;
  rule: PriceRule;
  targetPrice: number;
  functionName: string;
  createdAt: string;
}

export interface PatternSubscription {
  id: string;
  asset: string;
  pattern: PatternKind;
  count: number | null;
  pct: number | null;
  windowSecs: number | null;
  createdAt: string;
}

/** A quote of raw-opportunities; source is simulated, brapi or manual. */
export interface Quote {
  quoteId: string;
  asset: string;
  price: number;
  previousPrice: number | null;
  timestamp: string;
  source: string;
}

export interface RecentPrice {
  price: number;
  timestamp: string;
}

export interface RecentQuotes {
  asset: string;
  prices: RecentPrice[];
}

/** Health of the price source for one asset (system-status). */
export interface SourceStatus {
  asset: string;
  source: string;
  status: SourceState;
  lastQuoteAt: string | null;
  failingSince: string | null;
  lastError: string | null;
  timestamp: string;
  intervalSeconds?: number | null;
}

export interface PriceAlertDetails {
  rule: PriceRule;
  targetPrice: number;
  previousPrice: number;
}

export interface PatternAlertDetails {
  pattern: PatternKind;
  count: number | null;
  pct: number | null;
  windowSecs: number | null;
  prices: number[];
  dropPct: number | null;
}

interface AlertBase {
  id: string;
  subscriptionId: string;
  asset: string;
  price: number;
  quoteId: string;
  timestamp: string;
  source: string;
  receivedAt: string;
  readAt: string | null;
}

export type Alert =
  | (AlertBase & { kind: 'price'; details: PriceAlertDetails })
  | (AlertBase & { kind: 'pattern'; details: PatternAlertDetails });

export interface AlertPage {
  items: Alert[];
  page: number;
  pageSize: number;
  total: number;
}

export interface EmailPreferences {
  enabled: boolean;
  frequency: EmailFrequency;
}

/** GET /api/config: switches and limits of this deployment. */
export interface AppConfig {
  quoteSimulationEnabled: boolean;
  limits: { priceSubscriptions: number; patternSubscriptions: number };
}
