import { describeAlert, distanceToTarget, formatDuration, isStale, normalizeTicker, relativeTime, satisfiedNote } from './format';
import { Alert, SourceStatus } from './models';

// Intl puts a non-breaking space after "R$".
const plain = (s: string) => s.replace(/ /g, ' ');

describe('distanceToTarget', () => {
  it('describes a price above the target like the card shows it', () => {
    const d = distanceToTarget(41.2, 40);
    expect(d.direction).toBe('above');
    expect(plain(d.text)).toBe('3,0% acima de R$ 40');
  });

  it('keeps the cents of a target that has them', () => {
    expect(plain(distanceToTarget(39, 40.5).text)).toBe('3,7% abaixo de R$ 40,50');
  });

  it('treats less than half a cent as on the target', () => {
    expect(distanceToTarget(40.004, 40).direction).toBe('at');
  });
});

describe('satisfiedNote', () => {
  it('tells when the rule already holds, so the next alert waits for a crossing', () => {
    expect(satisfiedNote('gte', 41, 40)).toBe('Já acima do alvo: o próximo alerta sai no próximo cruzamento.');
    expect(satisfiedNote('lte', 39, 40)).toBe('Já abaixo do alvo: o próximo alerta sai no próximo cruzamento.');
    expect(satisfiedNote('gte', 40, 40)).toBe('Já no alvo: o próximo alerta sai no próximo cruzamento.');
  });

  it('says nothing while the target is still ahead', () => {
    expect(satisfiedNote('gte', 39, 40)).toBeNull();
    expect(satisfiedNote('lte', 41, 40)).toBeNull();
  });
});

describe('isStale', () => {
  const now = Date.parse('2026-12-07T13:00:00Z');
  const status = (s: Partial<SourceStatus>): SourceStatus => ({
    asset: 'PETR4', source: 'simulated', status: 'ok', lastQuoteAt: null, failingSince: null, lastError: null,
    timestamp: '2026-12-07T13:00:00Z', ...s,
  });

  it('flags a quote older than twice the polling interval', () => {
    expect(isStale('2026-12-07T12:59:49Z', status({ intervalSeconds: 5 }), now)).toBe(true);
    expect(isStale('2026-12-07T12:59:51Z', status({ intervalSeconds: 5 }), now)).toBe(false);
  });

  it('uses the source default when the interval is unknown', () => {
    expect(isStale('2026-12-07T12:52:00Z', status({ source: 'brapi' }), now)).toBe(false);
    expect(isStale('2026-12-07T12:49:00Z', status({ source: 'brapi' }), now)).toBe(true);
  });

  it('never flags while the market is closed', () => {
    expect(isStale('2026-12-06T20:00:00Z', status({ status: 'market_closed', intervalSeconds: 300 }), now)).toBe(false);
  });
});

describe('small formatters', () => {
  it('normalizes tickers like the API', () => {
    expect(normalizeTicker(' petr4.sa ')).toBe('PETR4');
  });

  it('writes relative times and durations in Portuguese', () => {
    const now = Date.parse('2026-12-07T13:00:00Z');
    expect(relativeTime('2026-12-07T12:59:56Z', now)).toBe('há 4 s');
    expect(relativeTime('2026-12-07T12:58:00Z', now)).toBe('há 2 min');
    expect(relativeTime('2026-12-06T12:00:00Z', now)).toBe('há 1 dia');
    expect(formatDuration(45)).toBe('45 s');
    expect(formatDuration(300)).toBe('5 min');
    expect(formatDuration(5400)).toBe('1 h 30 min');
  });
});

describe('describeAlert', () => {
  const base = {
    id: 'a1', subscriptionId: 's1', asset: 'PETR4', quoteId: 'q1', timestamp: '2026-12-07T13:00:00Z',
    source: 'manual', receivedAt: '2026-12-07T13:00:01Z', readAt: null,
  };

  it('describes a price crossing', () => {
    const alert: Alert = { ...base, kind: 'price', price: 40.1, details: { rule: 'gte', targetPrice: 40, previousPrice: 39.8 } };
    const text = describeAlert(alert);
    expect(plain(text.title)).toBe('PETR4 subiu até R$ 40');
    expect(plain(text.detail)).toBe('R$ 39,80 → R$ 40,10');
  });

  it('describes a percent drop with its window', () => {
    const alert: Alert = {
      ...base, kind: 'pattern', price: 38,
      details: { pattern: 'percent_drop', count: null, pct: 2, windowSecs: 300, prices: [40, 38], dropPct: 5 },
    };
    expect(describeAlert(alert).title).toBe('PETR4: queda de 5,0% em 5 min');
    expect(describeAlert(alert).detail).toBe('40,00 → 38,00 (limite 2%)');
  });
});
