import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AlertsService } from '../../core/alerts.service';
import { ConfigService } from '../../core/config.service';
import { SubscriptionsService } from '../../core/subscriptions.service';
import { AlertItem } from '../../shared/alert-item';
import { Icon } from '../../shared/icon';
import { PatternCard } from './pattern-card';
import { PriceCard } from './price-card';

@Component({
  selector: 'app-dashboard',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, AlertItem, PriceCard, PatternCard],
  template: `
    <div class="page">
      <div class="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 class="font-display text-3xl font-semibold tracking-tight">Painel</h1>
          <p class="mt-1 text-ink-2">Preços ao vivo dos ativos que você monitora e os alertas que eles geraram.</p>
        </div>
        <div class="flex flex-wrap gap-2">
          @if (config.quoteSimulation() && subs.assets().length) {
            <a routerLink="/simular" class="btn-secondary"><app-icon name="flask" [size]="16" />Simular cotação</a>
          }
          <a routerLink="/assinaturas/nova" class="btn-primary"><app-icon name="plus" [size]="16" />Nova assinatura</a>
        </div>
      </div>

      @if (!subs.loaded()) {
        <div class="mt-8 grid gap-4 md:grid-cols-2 lg:mr-[calc(20rem+1.5rem)] xl:mr-[calc(22rem+1.5rem)]" aria-busy="true" aria-label="Carregando assinaturas">
          @for (i of [1, 2]; track i) { <div class="card h-56 animate-pulse bg-surface/60"></div> }
        </div>
      } @else if (subs.loadFailed()) {
        <div class="card mt-8 flex flex-col items-start gap-3 p-6" role="alert">
          <p class="font-semibold">Não foi possível carregar suas assinaturas.</p>
          <button type="button" class="btn-secondary" (click)="subs.load()"><app-icon name="refresh" [size]="16" />Tentar de novo</button>
        </div>
      } @else if (!subs.price().length && !subs.pattern().length) {
        <section class="card mt-8 overflow-hidden" aria-labelledby="empty-title">
          <div class="grid gap-8 p-6 sm:p-10 md:grid-cols-[1fr_auto] md:items-center">
            <div>
              <h2 id="empty-title" class="font-display text-2xl font-semibold tracking-tight">Comece escolhendo um ativo</h2>
              <p class="mt-2 max-w-prose text-ink-2">
                Crie uma assinatura e o sistema passa a consultar o preço do ativo, avaliar suas regras e avisar você aqui,
                em tempo real, e por e-mail.
              </p>
              <ol class="mt-6 space-y-3 text-sm">
                <li class="flex gap-3"><span class="flex size-6 shrink-0 items-center justify-center rounded-full bg-night text-xs font-bold text-signal">1</span>
                  <span><strong>Alvo de preço:</strong> por exemplo, PETR4 subir até R$ 40.</span></li>
                <li class="flex gap-3"><span class="flex size-6 shrink-0 items-center justify-center rounded-full bg-night text-xs font-bold text-signal">2</span>
                  <span><strong>Padrão:</strong> por exemplo, VALE3 com 3 quedas seguidas.</span></li>
                @if (config.quoteSimulation()) {
                  <li class="flex gap-3"><span class="flex size-6 shrink-0 items-center justify-center rounded-full bg-night text-xs font-bold text-signal">3</span>
                    <span><strong>Simule uma cotação</strong> para ver o alerta chegar sem esperar o mercado.</span></li>
                }
              </ol>
              <div class="mt-8 flex flex-wrap gap-3">
                <a routerLink="/assinaturas/nova" class="btn-primary">Criar alvo de preço</a>
                <a routerLink="/assinaturas/nova" [queryParams]="{ tipo: 'padrao' }" class="btn-secondary">Criar padrão</a>
              </div>
            </div>
            <svg class="hidden w-56 text-brand md:block" viewBox="0 0 220 140" aria-hidden="true">
              <line x1="0" y1="52" x2="220" y2="52" stroke="currentColor" stroke-dasharray="4 5" opacity=".45" />
              <!-- Left end of the line: the price only gets there at the right, away from the label. -->
              <text x="2" y="44" font-size="11" fill="currentColor" opacity=".8">alvo</text>
              <path d="M4 112 L34 100 L58 108 L86 84 L112 92 L138 60 L164 70 L190 38 L216 46" fill="none" stroke="#17191d" stroke-width="2.5" stroke-linejoin="round" />
              <circle cx="190" cy="38" r="6" fill="#c8f169" stroke="#17191d" stroke-width="2" />
            </svg>
          </div>
        </section>
      } @else {
        <!-- Cards and alerts side by side from lg; every card in one grid, so no column is left half empty. -->
        <div class="page-columns mt-8">
          <section aria-labelledby="subs-title">
            <h2 id="subs-title" class="eyebrow">
              Suas assinaturas ·
              @if (subs.priceUsage(); as u) { {{ u.used }} de {{ u.limit }} {{ u.limit === 1 ? 'alvo de preço' : 'alvos de preço' }}, }
              @else { {{ subs.price().length }} {{ subs.price().length === 1 ? 'alvo de preço' : 'alvos de preço' }}, }
              @if (subs.patternUsage(); as u) { {{ u.used }} de {{ u.limit }} {{ u.limit === 1 ? 'padrão' : 'padrões' }} }
              @else { {{ subs.pattern().length }} {{ subs.pattern().length === 1 ? 'padrão' : 'padrões' }} }
            </h2>
            <ul class="mt-3 grid gap-4 md:grid-cols-2">
              @for (s of subs.price(); track s.id) { <li><app-price-card class="block h-full" [sub]="s" /></li> }
              @for (s of subs.pattern(); track s.id) { <li><app-pattern-card class="block h-full" [sub]="s" /></li> }
              <li>
                <div class="flex h-full min-h-32 flex-col justify-center gap-3 rounded-xl border border-dashed border-line-strong p-5">
                  <p class="text-sm font-semibold text-ink-2">Acompanhar mais um ativo</p>
                  <div class="flex flex-wrap gap-2">
                    <a routerLink="/assinaturas/nova" class="btn-secondary btn-sm"><app-icon name="target" [size]="14" />Alvo de preço</a>
                    <a routerLink="/assinaturas/nova" [queryParams]="{ tipo: 'padrao' }" class="btn-secondary btn-sm">
                      <app-icon name="wave" [size]="14" />Padrão
                    </a>
                  </div>
                </div>
              </li>
            </ul>
          </section>

          <aside class="card overflow-hidden lg:sticky lg:top-6" aria-labelledby="alerts-title">
            <div class="flex items-center justify-between gap-3 border-b border-line px-4 py-3">
              <h2 id="alerts-title" class="flex items-center gap-2 font-display text-base font-semibold">
                <app-icon name="bell" [size]="16" />Alertas recentes
              </h2>
              @if (alerts.unread()) {
                <a routerLink="/alertas" class="rounded-full bg-brand px-2 py-0.5 text-xs font-bold text-white tabular-nums hover:bg-brand-strong"
                  [attr.aria-label]="alerts.unread() + (alerts.unread() === 1 ? ' alerta não lido' : ' alertas não lidos') + ', abrir o histórico'">
                  {{ alerts.unread() }} <span class="font-semibold">{{ alerts.unread() === 1 ? 'novo' : 'novos' }}</span>
                </a>
              }
            </div>
            @if (!alerts.loaded()) {
              <p class="px-4 py-6 text-sm text-ink-3">Carregando…</p>
            } @else if (!alerts.recent().length) {
              <div class="px-4 py-8 text-center">
                <p class="text-sm font-semibold">Nenhum alerta ainda</p>
                <p class="mt-1 text-sm text-ink-3">Eles aparecem aqui no momento em que uma regra for atendida, sem recarregar a página.</p>
              </div>
            } @else {
              <ul class="divide-y divide-line">
                @for (a of alerts.recent(); track a.id) { <li><app-alert-item [alert]="a" [compact]="true" /></li> }
              </ul>
            }
            <div class="border-t border-line px-4 py-3">
              <a routerLink="/alertas" class="link inline-flex items-center gap-1.5 text-sm">
                Ver histórico completo
                @if (alerts.total() > alerts.recent().length) { <span class="font-normal text-ink-3">({{ alerts.total() }})</span> }
                <app-icon name="arrowRight" [size]="14" />
              </a>
            </div>
          </aside>
        </div>
      }
    </div>
  `,
})
export class Dashboard {
  protected readonly subs = inject(SubscriptionsService);
  protected readonly config = inject(ConfigService);
  protected readonly alerts = inject(AlertsService);
}
