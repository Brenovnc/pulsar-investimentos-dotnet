import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { errorMessage } from '../../core/api-errors';
import { ConfigService } from '../../core/config.service';
import {
  describeRule, distanceToTarget, formatBRL, formatNumber, formatPct, formatTarget, satisfiedNote,
} from '../../core/format';
import { MarketService } from '../../core/market.service';
import { PriceSubscription } from '../../core/models';
import { SubscriptionsService } from '../../core/subscriptions.service';
import { ToastService } from '../../core/toast.service';
import { Icon } from '../../shared/icon';
import { SourceBadge } from '../../shared/source-badge';
import { ConfirmRemove, QuoteFreshness } from './card-parts';

/** A price subscription with the live price, the distance to the target and whether the rule already holds. */
@Component({
  selector: 'app-price-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, SourceBadge, QuoteFreshness, ConfirmRemove],
  template: `
    @let s = sub();
    <article class="card flex h-full flex-col p-5" [attr.aria-labelledby]="'price-' + s.id">
      <div class="flex items-start justify-between gap-3">
        <div class="min-w-0">
          <h3 class="font-display text-xl font-semibold tracking-tight" [id]="'price-' + s.id">{{ s.asset }}</h3>
          <p class="mt-0.5 flex items-center gap-1.5 text-sm text-ink-2">
            <app-icon [name]="s.rule === 'gte' ? 'up' : 'down'" [size]="14" />
            Avisar quando {{ s.rule === 'gte' ? 'subir até' : 'cair até' }} {{ target() }}
          </p>
        </div>
        @if (quote(); as q) { <app-source-badge [source]="q.source" /> }
      </div>

      @if (quote(); as q) {
        <div class="mt-4">
          <p class="flex flex-wrap items-baseline gap-x-2.5 gap-y-1">
            <span class="font-display text-[2rem] leading-none font-semibold tracking-tight tabular-nums">{{ money(q.price) }}</span>
            @if (change(); as c) {
              <span class="inline-flex items-center gap-0.5 text-sm font-semibold tabular-nums"
                [class.text-up]="c.diff > 0" [class.text-down]="c.diff < 0" [class.text-ink-3]="c.diff === 0">
                @if (c.diff !== 0) { <app-icon [name]="c.diff > 0 ? 'up' : 'down'" [size]="14" /> }
                {{ c.text }}
                <span class="sr-only">desde a cotação anterior</span>
              </span>
            }
          </p>
          @if (distance(); as d) {
            <p class="mt-2 flex items-center gap-1.5 text-sm font-medium text-ink-2 tabular-nums">
              <span aria-hidden="true" class="text-ink-3">{{ d.direction === 'above' ? '▲' : d.direction === 'below' ? '▼' : '●' }}</span>
              {{ d.text }}
            </p>
          }
        </div>
        @if (note(); as n) {
          <p class="mt-3 flex gap-2 rounded-lg bg-brand-soft px-3 py-2 text-sm text-brand-strong">
            <app-icon name="info" [size]="16" class="mt-0.5" />{{ n }}
          </p>
        }
      } @else {
        <p class="mt-4 font-display text-[2rem] leading-none font-semibold text-line-strong" aria-hidden="true">R$ —</p>
      }

      <div class="mt-auto pt-4">
        <app-quote-freshness [asset]="s.asset" />
        <div class="mt-3 flex flex-wrap items-center gap-1 border-t border-line pt-3">
          <a class="btn-ghost btn-sm" routerLink="/alertas" [queryParams]="{ assinatura: s.id }">
            <app-icon name="bell" [size]="14" />Alertas<span class="sr-only"> de {{ s.asset }}</span>
          </a>
          @if (config.quoteSimulation()) {
            <a class="btn-ghost btn-sm" routerLink="/simular" [queryParams]="{ ativo: s.asset }">
              <app-icon name="flask" [size]="14" />Simular<span class="sr-only"> cotação de {{ s.asset }}</span>
            </a>
          }
          <span class="ml-auto"><app-confirm-remove [what]="s.asset + ', ' + rule()" [busy]="removing()" (confirm)="remove()" /></span>
        </div>
      </div>
    </article>
  `,
})
export class PriceCard {
  protected readonly config = inject(ConfigService);
  private readonly market = inject(MarketService);
  private readonly subscriptions = inject(SubscriptionsService);
  private readonly toast = inject(ToastService);

  readonly sub = input.required<PriceSubscription>();

  protected readonly money = formatBRL;
  protected readonly removing = signal(false);
  protected readonly rule = computed(() => describeRule(this.sub().rule, this.sub().targetPrice));
  protected readonly target = computed(() => formatTarget(this.sub().targetPrice));
  protected readonly quote = computed(() => this.market.quotes()[this.sub().asset]);
  protected readonly distance = computed(() => {
    const q = this.quote();
    return q ? distanceToTarget(q.price, this.sub().targetPrice) : null;
  });
  protected readonly note = computed(() => {
    const q = this.quote();
    return q ? satisfiedNote(this.sub().rule, q.price, this.sub().targetPrice) : null;
  });
  protected readonly change = computed(() => {
    const q = this.quote();
    if (!q || q.previousPrice == null || q.previousPrice === 0) return null;
    const diff = q.price - q.previousPrice;
    const sign = diff > 0 ? '+' : diff < 0 ? '−' : '';
    return { diff, text: `${sign}${formatNumber(Math.abs(diff))} (${sign}${formatPct(Math.abs((diff / q.previousPrice) * 100))})` };
  });

  protected async remove(): Promise<void> {
    this.removing.set(true);
    try {
      await this.subscriptions.removePrice(this.sub().id);
      this.toast.show(`Assinatura de ${this.sub().asset} removida.`);
    } catch (err) {
      this.toast.show(errorMessage(err, 'Não foi possível remover a assinatura.'), 'error');
      this.removing.set(false);
    }
  }
}
