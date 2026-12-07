import { Alert, PatternKind, PatternSubscription, PriceRule, SourceStatus } from './models';

// Pure formatting and market rules for the interface (pt-BR). No Angular here, so it is easy to test.

const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
const brlWhole = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL', maximumFractionDigits: 0 });
const decimal2 = new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const pct1 = new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const pctUpTo2 = new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 2 });
const time = new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
const dateTime = new Intl.DateTimeFormat('pt-BR', {
  day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit',
});

export const TICKER = /^[A-Z]{4}\d{1,2}$/;

/** "petr4.sa" -> "PETR4", like the API. */
export function normalizeTicker(input: string): string {
  const t = input.trim().toUpperCase();
  return t.endsWith('.SA') ? t.slice(0, -3) : t;
}

export function formatBRL(value: number): string {
  return brl.format(value);
}

/** Targets are usually round numbers: "R$ 40" instead of "R$ 40,00", but "R$ 40,50" keeps its cents. */
export function formatTarget(value: number): string {
  return Number.isInteger(value) ? brlWhole.format(value) : brl.format(value);
}

/** Plain number with two decimals ("41,20"), for sequences of prices. */
export function formatNumber(value: number): string {
  return decimal2.format(value);
}

export function formatPct(value: number): string {
  return `${pct1.format(value)}%`;
}

/** Parameter percentages as typed by the user: 2 -> "2%", 1.5 -> "1,5%". */
export function formatParamPct(value: number): string {
  return `${pctUpTo2.format(value)}%`;
}

export function formatTime(iso: string): string {
  return time.format(new Date(iso));
}

/** "hoje, 14:02:13" or "06/12/2026, 09:30". */
export function formatDateTime(iso: string, nowMs: number): string {
  const d = new Date(iso);
  return d.toDateString() === new Date(nowMs).toDateString() ? `hoje, ${time.format(d)}` : dateTime.format(d);
}

export function relativeTime(iso: string, nowMs: number): string {
  const secs = Math.max(0, Math.floor((nowMs - new Date(iso).getTime()) / 1000));
  if (secs < 2) return 'agora';
  if (secs < 60) return `há ${secs} s`;
  const mins = Math.floor(secs / 60);
  if (mins < 60) return `há ${mins} min`;
  const hours = Math.floor(mins / 60);
  if (hours < 24) return `há ${hours} h`;
  const days = Math.floor(hours / 24);
  return days === 1 ? 'há 1 dia' : `há ${days} dias`;
}

/** 45 -> "45 s", 300 -> "5 min", 5400 -> "1 h 30 min". */
export function formatDuration(totalSecs: number): string {
  if (totalSecs < 60) return `${totalSecs} s`;
  const hours = Math.floor(totalSecs / 3600);
  const mins = Math.floor((totalSecs % 3600) / 60);
  const secs = totalSecs % 60;
  const parts: string[] = [];
  if (hours) parts.push(`${hours} h`);
  if (mins) parts.push(`${mins} min`);
  if (secs) parts.push(`${secs} s`);
  return parts.join(' ');
}

export type Direction = 'above' | 'below' | 'at';

/** Where the price is relative to the target: "3,0% acima de R$ 40". */
export function distanceToTarget(price: number, target: number): { direction: Direction; text: string } {
  const diff = price - target;
  if (Math.abs(diff) < 0.005) return { direction: 'at', text: `no alvo de ${formatTarget(target)}` };
  const pct = formatPct(Math.abs(diff / target) * 100);
  return diff > 0
    ? { direction: 'above', text: `${pct} acima de ${formatTarget(target)}` }
    : { direction: 'below', text: `${pct} abaixo de ${formatTarget(target)}` };
}

/** True when the rule already holds, so the next alert only comes with the next crossing. */
export function ruleSatisfied(rule: PriceRule, price: number, target: number): boolean {
  return rule === 'gte' ? price >= target : price <= target;
}

export function satisfiedNote(rule: PriceRule, price: number, target: number): string | null {
  if (!ruleSatisfied(rule, price, target)) return null;
  const where = Math.abs(price - target) < 0.005 ? 'Já no alvo' : rule === 'gte' ? 'Já acima do alvo' : 'Já abaixo do alvo';
  return `${where}: o próximo alerta sai no próximo cruzamento.`;
}

export function describeRule(rule: PriceRule, target: number): string {
  return `${rule === 'gte' ? 'Subir até' : 'Cair até'} ${formatTarget(target)}`;
}

export const SOURCE_LABELS: Record<string, string> = { simulated: 'Simulado', brapi: 'brapi', manual: 'Manual' };

export function sourceLabel(source: string): string {
  return SOURCE_LABELS[source] ?? source;
}

/** Fallback when the ingestor has not told its polling interval yet (same defaults as its configuration). */
const DEFAULT_INTERVAL_SECS: Record<string, number> = { simulated: 5, brapi: 300 };

/** A quote is late when older than twice the source's polling interval. Never while the market is closed. */
export function isStale(lastQuoteIso: string, status: SourceStatus | undefined, nowMs: number): boolean {
  if (status?.status === 'market_closed') return false;
  const interval = status?.intervalSeconds ?? DEFAULT_INTERVAL_SECS[status?.source ?? 'simulated'] ?? 5;
  return nowMs - new Date(lastQuoteIso).getTime() > 2 * interval * 1000;
}

export const PATTERN_INFO: Record<PatternKind, { label: string; explain: string }> = {
  consecutive_drops: {
    label: 'Quedas seguidas',
    explain: 'Avisa quando o preço cai N cotações seguidas, cada uma menor que a anterior. Um preço igual quebra a sequência.',
  },
  consecutive_rises: {
    label: 'Altas seguidas',
    explain: 'Avisa quando o preço sobe N cotações seguidas, cada uma maior que a anterior. Um preço igual quebra a sequência.',
  },
  percent_drop: {
    label: 'Queda percentual na janela',
    explain: 'Avisa quando o preço atual está X% ou mais abaixo do primeiro preço dentro da janela de tempo escolhida.',
  },
};

export function describePattern(p: Pick<PatternSubscription, 'pattern' | 'count' | 'pct' | 'windowSecs'>): string {
  switch (p.pattern) {
    case 'consecutive_drops':
      return `Avisa após ${p.count} quedas seguidas.`;
    case 'consecutive_rises':
      return `Avisa após ${p.count} altas seguidas.`;
    case 'percent_drop':
      return `Avisa numa queda de ${formatParamPct(p.pct ?? 0)} ou mais em ${formatDuration(p.windowSecs ?? 0)}.`;
  }
}

/** Title and one line of detail for an alert, in the user's language. */
export function describeAlert(a: Alert): { title: string; detail: string } {
  if (a.kind === 'price') {
    const d = a.details;
    return {
      title: `${a.asset} ${d.rule === 'gte' ? 'subiu até' : 'caiu até'} ${formatTarget(d.targetPrice)}`,
      detail: `${formatBRL(d.previousPrice)} → ${formatBRL(a.price)}`,
    };
  }
  const d = a.details;
  const sequence = d.prices.map(formatNumber).join(' → ');
  switch (d.pattern) {
    case 'consecutive_drops':
      return { title: `${a.asset}: ${d.count} quedas seguidas`, detail: sequence };
    case 'consecutive_rises':
      return { title: `${a.asset}: ${d.count} altas seguidas`, detail: sequence };
    case 'percent_drop':
      return {
        title: `${a.asset}: queda de ${formatPct(d.dropPct ?? 0)} em ${formatDuration(d.windowSecs ?? 0)}`,
        detail: `${sequence} (limite ${formatParamPct(d.pct ?? 0)})`,
      };
  }
}
