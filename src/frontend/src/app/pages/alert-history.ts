import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AlertsService } from '../core/alerts.service';
import { errorMessage } from '../core/api-errors';
import { ConfigService } from '../core/config.service';
import { PATTERN_INFO, describeRule } from '../core/format';
import { MarketService } from '../core/market.service';
import { Alert } from '../core/models';
import { SubscriptionsService } from '../core/subscriptions.service';
import { AlertItem } from '../shared/alert-item';
import { Icon } from '../shared/icon';

const PAGE_SIZE = 20;

/** Every alert of the user, newest first, a page at a time; ?assinatura= filters by subscription. */
@Component({
  selector: 'app-alert-history',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, AlertItem],
  template: `
    <div class="page">
      <div class="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 class="font-display text-3xl font-semibold tracking-tight">Histórico de alertas</h1>
          <p class="mt-1 text-ink-2">
            @if (total() !== null) { {{ total() }} {{ total() === 1 ? 'alerta' : 'alertas' }}{{ filterLabel() ? ' de ' + filterLabel() : '' }}. }
            Os novos entram no topo em tempo real.
          </p>
        </div>
        <div class="w-full sm:w-72">
          <label for="h-filter" class="field-label">Assinatura</label>
          <select id="h-filter" class="input" [value]="assinatura() ?? ''" (change)="filter($any($event.target).value)">
            <option value="">Todas</option>
            @for (o of filterOptions(); track o.id) { <option [value]="o.id">{{ o.label }}</option> }
          </select>
        </div>
      </div>

      <section class="card mt-6 overflow-hidden" aria-labelledby="list-title" [attr.aria-busy]="loading()">
        <h2 id="list-title" class="sr-only">Alertas, página {{ page() }}</h2>
        @if (error(); as e) {
          <div class="flex flex-col items-start gap-3 p-6" role="alert">
            <p class="font-semibold">{{ e }}</p>
            <button type="button" class="btn-secondary" (click)="load()"><app-icon name="refresh" [size]="16" />Tentar de novo</button>
          </div>
        } @else if (loading() && !items().length) {
          <p class="p-6 text-sm text-ink-3">Carregando…</p>
        } @else if (!items().length) {
          <div class="p-10 text-center">
            <p class="font-semibold">Nenhum alerta {{ filterLabel() ? 'desta assinatura ' : '' }}ainda</p>
            @if (config.quoteSimulation()) {
              <p class="mt-1 text-sm text-ink-3">
                Quer ver um agora? <a routerLink="/simular" class="link">Simule uma cotação</a> que cruze um dos seus alvos.
              </p>
            }
          </div>
        } @else {
          <ul class="divide-y divide-line" [class.opacity-60]="loading()">
            @for (a of items(); track a.id) { <li><app-alert-item [alert]="a" /></li> }
          </ul>
        }
      </section>

      @if (pages() > 1) {
        <nav class="mt-4 flex items-center justify-between gap-3" aria-label="Paginação">
          <button type="button" class="btn-secondary" [disabled]="page() <= 1 || loading()" (click)="go(page() - 1)">
            <app-icon name="chevronLeft" [size]="16" />Anterior
          </button>
          <p class="text-sm text-ink-2 tabular-nums" aria-live="polite">Página {{ page() }} de {{ pages() }}</p>
          <button type="button" class="btn-secondary" [disabled]="page() >= pages() || loading()" (click)="go(page() + 1)">
            Próxima<app-icon name="chevronRight" [size]="16" />
          </button>
        </nav>
      }
    </div>
  `,
})
export class AlertHistory {
  protected readonly config = inject(ConfigService);
  private readonly alerts = inject(AlertsService);
  private readonly subs = inject(SubscriptionsService);
  private readonly router = inject(Router);

  /** Query parameters, bound by the router. */
  readonly assinatura = input<string>();
  readonly pagina = input<string>();

  protected readonly page = computed(() => Math.max(1, Number.parseInt(this.pagina() ?? '1', 10) || 1));
  protected readonly items = signal<Alert[]>([]);
  protected readonly total = signal<number | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly pages = computed(() => Math.max(1, Math.ceil((this.total() ?? 0) / PAGE_SIZE)));

  protected readonly filterOptions = computed(() => [
    ...this.subs.price().map((s) => ({ id: s.id, label: `${s.asset} · ${describeRule(s.rule, s.targetPrice)}` })),
    ...this.subs.pattern().map((s) => ({ id: s.id, label: `${s.asset} · ${PATTERN_INFO[s.pattern].label}` })),
  ]);
  protected readonly filterLabel = computed(() => {
    const id = this.assinatura();
    return id ? (this.filterOptions().find((o) => o.id === id)?.label ?? 'uma assinatura removida') : null;
  });

  constructor() {
    effect(() => void this.load());

    // A live alert goes on top of the first page when it matches the filter.
    const sub = inject(MarketService).alerts$.subscribe((a) => {
      const filter = this.assinatura();
      if (this.page() !== 1 || (filter && a.subscriptionId !== filter) || this.items().some((i) => i.id === a.id)) return;
      this.items.update((list) => [a, ...list].slice(0, PAGE_SIZE));
      this.total.update((n) => (n ?? 0) + 1);
    });
    inject(DestroyRef).onDestroy(() => sub.unsubscribe());
  }

  protected async load(): Promise<void> {
    const page = this.page();
    const filter = this.assinatura();
    this.loading.set(true);
    this.error.set(null);
    try {
      const result = await this.alerts.page(page, PAGE_SIZE, filter || undefined);
      // Ignore an answer that a newer navigation already replaced.
      if (page !== this.page() || filter !== this.assinatura()) return;
      this.items.set(result.items);
      this.total.set(result.total);
    } catch (err) {
      this.error.set(errorMessage(err, 'Não foi possível carregar os alertas.'));
    } finally {
      this.loading.set(false);
    }
  }

  protected go(page: number): void {
    void this.router.navigate([], { queryParams: { pagina: page === 1 ? null : page }, queryParamsHandling: 'merge' });
    document.getElementById('list-title')?.closest('section')?.scrollIntoView({ block: 'start' });
  }

  protected filter(id: string): void {
    void this.router.navigate([], { queryParams: { assinatura: id || null, pagina: null } });
  }
}
