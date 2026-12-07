import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { Clock } from '../../core/clock';
import { formatDateTime, isStale, relativeTime } from '../../core/format';
import { MarketService } from '../../core/market.service';
import { Icon } from '../../shared/icon';

/** "Última cotação há 4 s", or the late / market closed / failing state of the asset's quotes. */
@Component({
  selector: 'app-quote-freshness',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    @let q = quote();
    @let s = status();
    @if (!q) {
      <p class="flex items-center gap-1.5 text-xs text-ink-3">
        <app-icon name="clock" [size]="14" />
        @if (s?.status === 'failing') { Sem cotações: a fonte de preços está falhando. }
        @else if (s?.status === 'market_closed') { Mercado fechado: a primeira cotação chega na abertura. }
        @else { Aguardando a primeira cotação… }
      </p>
    } @else if (stale()) {
      <p class="inline-flex items-center gap-1.5 rounded-md border border-warn-line bg-warn-soft px-2 py-1 text-xs font-semibold text-warn">
        <app-icon name="warning" [size]="14" />
        Sem cotações recentes · última {{ ago() }}
      </p>
    } @else {
      <p class="flex items-center gap-1.5 text-xs text-ink-3">
        <app-icon name="clock" [size]="14" />
        <span>Última cotação <time [attr.datetime]="q.timestamp" [attr.title]="exact()">{{ ago() }}</time></span>
      </p>
    }
    @if (q && s?.status === 'market_closed') {
      <p class="mt-1 text-xs text-ink-3">Mercado fechado: a brapi só é consultada no pregão (dias úteis, 10h às 17h).</p>
    }
  `,
})
export class QuoteFreshness {
  private readonly market = inject(MarketService);
  private readonly clock = inject(Clock);

  readonly asset = input.required<string>();

  protected readonly quote = computed(() => this.market.quotes()[this.asset()]);
  protected readonly status = computed(() => this.market.statuses()[this.asset()]);
  protected readonly ago = computed(() => {
    const q = this.quote();
    return q ? relativeTime(q.timestamp, this.clock.now()) : '';
  });
  protected readonly exact = computed(() => {
    const q = this.quote();
    return q ? formatDateTime(q.timestamp, this.clock.now()) : '';
  });
  protected readonly stale = computed(() => {
    const q = this.quote();
    return !!q && isStale(q.timestamp, this.status(), this.clock.now());
  });
}

/** "Remover" asks once more before deleting. */
@Component({
  selector: 'app-confirm-remove',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    @if (!asking()) {
      <button type="button" class="btn-ghost btn-sm text-ink-3 hover:text-down" (click)="asking.set(true)" [disabled]="busy()">
        <app-icon name="trash" [size]="14" />Remover<span class="sr-only">: {{ what() }}</span>
      </button>
    } @else {
      <span class="flex flex-wrap items-center gap-2" role="group" [attr.aria-label]="'Confirmar remoção de ' + what()">
        <span class="text-xs font-semibold text-down">Remover?</span>
        <button type="button" class="btn-danger btn-sm" (click)="confirm.emit()" [disabled]="busy()">
          {{ busy() ? 'Removendo…' : 'Sim, remover' }}
        </button>
        <button type="button" class="btn-ghost btn-sm" (click)="asking.set(false)" [disabled]="busy()">Cancelar</button>
      </span>
    }
  `,
})
export class ConfirmRemove {
  readonly what = input.required<string>();
  readonly busy = input(false);
  readonly confirm = output<void>();
  protected readonly asking = signal(false);
}
