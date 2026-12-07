import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { formatBRL, formatPct, formatTime } from '../core/format';
import { RecentPrice } from '../core/models';

// Drawing box: the SVG stretches to the card width; the line keeps 2px with non-scaling-stroke and the markers are
// HTML dots placed in percent, so nothing gets squashed.
const W = 100;
const H = 40;
const PAD = 3;

/**
 * Small line of the latest prices of one asset. One series, so no legend: the card title names it. Hover, touch or
 * arrow keys read out any point; the full sequence is in a screen-reader summary.
 */
@Component({
  selector: 'app-sparkline',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (prices().length < 2) {
      <p class="flex h-16 items-center justify-center rounded-lg border border-dashed border-line text-sm text-ink-3">
        Aguardando cotações para o gráfico…
      </p>
    } @else {
      <figure class="m-0">
        <div class="relative h-16 touch-none rounded-md outline-offset-4 select-none" tabindex="0" role="img"
          [attr.aria-label]="summary()" (pointermove)="onPointer($event)" (pointerdown)="onPointer($event)"
          (pointerleave)="active.set(null)" (blur)="active.set(null)" (keydown)="onKey($event)">
          <svg class="absolute inset-0 h-full w-full overflow-visible text-brand" [attr.viewBox]="'0 0 ' + W + ' ' + H"
            preserveAspectRatio="none" aria-hidden="true">
            <line x1="0" [attr.x2]="W" [attr.y1]="H - PAD" [attr.y2]="H - PAD" class="stroke-line" stroke-width="1"
              vector-effect="non-scaling-stroke" />
            <polyline [attr.points]="polyline()" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"
              stroke-linecap="round" vector-effect="non-scaling-stroke" />
          </svg>
          @if (activePoint(); as p) {
            <span class="absolute top-0 bottom-0 w-px bg-ink-3/50" [style.left.%]="p.x" aria-hidden="true"></span>
          }
          @let marker = activePoint() ?? lastPoint();
          <span class="absolute size-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full bg-brand ring-2 ring-surface"
            [style.left.%]="marker.x" [style.top.%]="marker.y" aria-hidden="true"></span>
        </div>
        <figcaption class="mt-1.5 flex items-baseline justify-between gap-2 text-xs text-ink-3 tabular-nums" aria-live="polite">
          @if (activePoint(); as p) {
            <span class="font-semibold text-ink">{{ money(p.price) }}</span>
            <span>às {{ time(p.timestamp) }}</span>
          } @else {
            <span>mín. {{ money(range().min) }} · máx. {{ money(range().max) }}</span>
            <span>{{ prices().length }} cotações</span>
          }
        </figcaption>
      </figure>
    }
  `,
})
export class Sparkline {
  readonly prices = input.required<RecentPrice[]>();

  protected readonly W = W;
  protected readonly H = H;
  protected readonly PAD = PAD;
  protected readonly active = signal<number | null>(null);
  protected readonly money = formatBRL;
  protected readonly time = formatTime;

  protected readonly range = computed(() => {
    const values = this.prices().map((p) => p.price);
    return { min: Math.min(...values), max: Math.max(...values) };
  });

  /** Points in percent of the box (x: 0-100, y: 0-100 from the top). */
  private readonly points = computed(() => {
    const prices = this.prices();
    const { min, max } = this.range();
    const span = max - min;
    const usable = 100 - (2 * PAD * 100) / H;
    return prices.map((p, i) => ({
      ...p,
      x: prices.length === 1 ? 50 : (i / (prices.length - 1)) * 100,
      // A flat series sits in the middle.
      y: span === 0 ? 50 : (PAD * 100) / H + (1 - (p.price - min) / span) * usable,
    }));
  });

  protected readonly polyline = computed(() =>
    this.points().map((p) => `${(p.x * W) / 100},${(p.y * H) / 100}`).join(' '),
  );
  protected readonly lastPoint = computed(() => this.points()[this.points().length - 1]);
  protected readonly activePoint = computed(() => {
    const i = this.active();
    return i === null ? null : (this.points()[i] ?? null);
  });

  protected readonly summary = computed(() => {
    const prices = this.prices();
    const first = prices[0].price;
    const last = prices[prices.length - 1].price;
    const change = first === 0 ? 0 : ((last - first) / first) * 100;
    const trend = Math.abs(change) < 0.05 ? 'estável' : change > 0 ? `alta de ${formatPct(change)}` : `queda de ${formatPct(-change)}`;
    return `Gráfico das últimas ${prices.length} cotações: de ${formatBRL(first)} a ${formatBRL(last)}, ${trend}. ` +
      `Mínimo ${formatBRL(this.range().min)}, máximo ${formatBRL(this.range().max)}. Use as setas para ler cada ponto.`;
  });

  protected onPointer(event: PointerEvent): void {
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const ratio = Math.min(1, Math.max(0, (event.clientX - box.left) / box.width));
    this.active.set(Math.round(ratio * (this.prices().length - 1)));
  }

  protected onKey(event: KeyboardEvent): void {
    const last = this.prices().length - 1;
    const current = this.active() ?? last;
    const next =
      event.key === 'ArrowLeft' ? Math.max(0, current - 1)
      : event.key === 'ArrowRight' ? Math.min(last, current + 1)
      : event.key === 'Home' ? 0
      : event.key === 'End' ? last
      : null;
    if (next === null) return;
    event.preventDefault();
    this.active.set(next);
  }
}
