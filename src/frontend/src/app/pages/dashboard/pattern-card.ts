import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { errorMessage } from '../../core/api-errors';
import { ConfigService } from '../../core/config.service';
import { PATTERN_INFO, describePattern, formatBRL } from '../../core/format';
import { MarketService } from '../../core/market.service';
import { PatternSubscription } from '../../core/models';
import { SubscriptionsService } from '../../core/subscriptions.service';
import { ToastService } from '../../core/toast.service';
import { Icon } from '../../shared/icon';
import { SourceBadge } from '../../shared/source-badge';
import { Sparkline } from '../../shared/sparkline';
import { ConfirmRemove, QuoteFreshness } from './card-parts';

/** A pattern subscription with its parameters and the latest prices of the asset. */
@Component({
  selector: 'app-pattern-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, SourceBadge, Sparkline, QuoteFreshness, ConfirmRemove],
  template: `
    @let s = sub();
    <article class="card flex h-full flex-col p-5" [attr.aria-labelledby]="'pattern-' + s.id">
      <div class="flex items-start justify-between gap-3">
        <div class="min-w-0">
          <h3 class="font-display text-xl font-semibold tracking-tight" [id]="'pattern-' + s.id">
            {{ s.asset }} <span class="text-base font-medium text-ink-2">· {{ label() }}</span>
          </h3>
          <p class="mt-0.5 flex items-center gap-1.5 text-sm text-ink-2">
            <app-icon name="wave" [size]="14" />{{ params() }}
          </p>
        </div>
        @if (quote(); as q) { <app-source-badge [source]="q.source" /> }
      </div>

      <div class="mt-4">
        <app-sparkline [prices]="recent()" />
      </div>
      @if (quote(); as q) {
        <p class="mt-2 text-sm text-ink-2">
          Agora <span class="font-semibold text-ink tabular-nums">{{ money(q.price) }}</span>
        </p>
      }

      <div class="mt-auto pt-4">
        <app-quote-freshness [asset]="s.asset" />
        <div class="mt-3 flex flex-wrap items-center gap-1 border-t border-line pt-3">
          <a class="btn-ghost btn-sm" routerLink="/alertas" [queryParams]="{ assinatura: s.id }">
            <app-icon name="bell" [size]="14" />Alertas<span class="sr-only"> de {{ s.asset }}, {{ label() }}</span>
          </a>
          @if (config.quoteSimulation()) {
            <a class="btn-ghost btn-sm" routerLink="/simular" [queryParams]="{ ativo: s.asset }">
              <app-icon name="flask" [size]="14" />Simular<span class="sr-only"> cotação de {{ s.asset }}</span>
            </a>
          }
          <span class="ml-auto"><app-confirm-remove [what]="s.asset + ', ' + label()" [busy]="removing()" (confirm)="remove()" /></span>
        </div>
      </div>
    </article>
  `,
})
export class PatternCard {
  protected readonly config = inject(ConfigService);
  private readonly market = inject(MarketService);
  private readonly subscriptions = inject(SubscriptionsService);
  private readonly toast = inject(ToastService);

  readonly sub = input.required<PatternSubscription>();

  protected readonly money = formatBRL;
  protected readonly removing = signal(false);
  protected readonly label = computed(() => PATTERN_INFO[this.sub().pattern].label);
  protected readonly params = computed(() => describePattern(this.sub()));
  protected readonly quote = computed(() => this.market.quotes()[this.sub().asset]);
  protected readonly recent = computed(() => this.market.recent()[this.sub().asset] ?? []);

  protected async remove(): Promise<void> {
    this.removing.set(true);
    try {
      await this.subscriptions.removePattern(this.sub().id);
      this.toast.show(`Padrão de ${this.sub().asset} removido.`);
    } catch (err) {
      this.toast.show(errorMessage(err, 'Não foi possível remover a assinatura.'), 'error');
      this.removing.set(false);
    }
  }
}
