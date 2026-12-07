import { HttpClient } from '@angular/common/http';
import {
  ChangeDetectionStrategy, Component, computed, effect, inject, input, linkedSignal, signal, untracked,
} from '@angular/core';
import { FormField, form, max, min, required, submit, validate } from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { errorMessage, fieldErrors } from '../core/api-errors';
import { distanceToTarget, formatBRL, formatTarget, formatTime } from '../core/format';
import { MarketService } from '../core/market.service';
import { Quote } from '../core/models';
import { SubscriptionsService } from '../core/subscriptions.service';
import { ToastService } from '../core/toast.service';
import { Icon } from '../shared/icon';
import { SourceBadge } from '../shared/source-badge';
import { focusFirstInvalid } from './auth-page';

interface SimModel {
  asset: string;
  price: number | null;
}

const round2 = (v: number) => Math.round(v * 100) / 100;
const empty = (v: number | null) => v === null || Number.isNaN(v);

@Component({
  selector: 'app-simulate',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormField, RouterLink, Icon, SourceBadge],
  template: `
    <div class="page">
      <h1 class="font-display text-3xl font-semibold tracking-tight">Simular cotação</h1>
      <p class="mt-1 text-ink-2">Envie um preço para um ativo que você monitora e veja o sistema reagir sem esperar o mercado.</p>

      <div class="page-columns mt-6">
      <!-- First in reading order (and on top on phones); the side column from lg. -->
      <aside class="flex gap-3 rounded-xl border border-warn-line bg-warn-soft p-4 text-sm text-warn lg:col-start-2 lg:row-start-1" aria-labelledby="sim-note">
        <app-icon name="flask" class="mt-0.5" />
        <div>
          <p id="sim-note" class="font-semibold">Só afeta a demonstração.</p>
          <p class="mt-1">
            Nenhum preço real é alterado. A cotação entra no mesmo fluxo das cotações da fonte, com o selo
            <strong>Manual</strong>: suas regras são avaliadas, alertas e e-mails podem sair, e quem também monitora o ativo
            a vê. A próxima cotação da fonte segue normalmente (no modo simulado, a partir do valor enviado).
            Limite de 6 envios por minuto.
          </p>
        </div>
      </aside>

      <div class="min-w-0 lg:col-start-1 lg:row-start-1">
      @if (subs.loaded() && !subs.assets().length) {
        <div class="card p-6">
          <p class="font-semibold">Você ainda não monitora nenhum ativo.</p>
          <p class="mt-1 text-sm text-ink-2">Só é possível simular ativos com pelo menos uma assinatura.</p>
          <a routerLink="/assinaturas/nova" class="btn-primary mt-4">Criar assinatura</a>
        </div>
      } @else {
        <form class="card space-y-6 p-5 sm:p-7" (submit)="send($event)" novalidate aria-label="Enviar cotação manual">
          <div class="grid gap-5 sm:grid-cols-2">
            <div>
              <label for="s-asset" class="field-label">Ativo</label>
              <select id="s-asset" class="input font-mono" [formField]="f.asset" [attr.aria-invalid]="!!err(f.asset())"
                [attr.aria-describedby]="err(f.asset()) ? 's-asset-error' : null">
                @for (a of subs.assets(); track a) { <option [value]="a">{{ a }}</option> }
              </select>
              @if (err(f.asset()); as e) {
                <p id="s-asset-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              }
            </div>
            <div>
              <label for="s-price" class="field-label">Preço</label>
              <div class="relative">
                <span class="pointer-events-none absolute inset-y-0 left-3 flex items-center text-ink-3" aria-hidden="true">R$</span>
                <input id="s-price" type="number" inputmode="decimal" step="0.01" class="input pl-10 tabular-nums"
                  [formField]="f.price" [attr.aria-invalid]="!!err(f.price())"
                  [attr.aria-describedby]="err(f.price()) ? 's-price-error' : 's-price-hint'" />
              </div>
              @if (err(f.price()); as e) {
                <p id="s-price-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              } @else {
                <p id="s-price-hint" class="field-hint">
                  @if (current(); as q) { Atual: <span class="font-semibold tabular-nums text-ink-2">{{ money(q.price) }}</span> }
                  @else { Ainda sem cotação para este ativo. }
                </p>
              }
            </div>
          </div>

          @if (current(); as q) {
            <div>
              <p class="field-label" id="adjust-label">Ajuste rápido a partir do preço atual</p>
              <div class="flex flex-wrap gap-2" role="group" aria-labelledby="adjust-label">
                @for (step of steps; track step) {
                  <button type="button" class="btn-secondary btn-sm tabular-nums" (click)="setPrice(q.price * (1 + step / 100))">
                    <app-icon [name]="step > 0 ? 'up' : 'down'" [size]="14" />{{ step > 0 ? '+' : '−' }}{{ abs(step) }}%
                  </button>
                }
              </div>
            </div>
          }

          @if (targets().length) {
            <div>
              <p class="field-label">Seus alvos em {{ model().asset }}</p>
              <ul class="space-y-2">
                @for (t of targets(); track t.id) {
                  <li class="flex flex-wrap items-center gap-x-3 gap-y-2 rounded-lg border border-line px-3 py-2.5 text-sm">
                    <span class="font-semibold"><app-icon [name]="t.rule === 'gte' ? 'up' : 'down'" [size]="14" /> {{ t.rule === 'gte' ? '≥' : '≤' }} {{ target(t.targetPrice) }}</span>
                    <span class="text-ink-3">{{ t.hint }}</span>
                    <span class="ml-auto flex gap-2">
                      <button type="button" class="btn-ghost btn-sm tabular-nums" (click)="setPrice(t.targetPrice * 0.99)">Logo abaixo</button>
                      <button type="button" class="btn-ghost btn-sm tabular-nums" (click)="setPrice(t.targetPrice * 1.01)">Logo acima</button>
                    </span>
                  </li>
                }
              </ul>
              <p class="field-hint">Um alerta de preço só sai no cruzamento: a cotação anterior do outro lado do alvo e a nova atendendo à regra.</p>
            </div>
          }

          @if (formError(); as e) {
            <p class="flex gap-2 rounded-lg border border-down/30 bg-down-soft p-3 text-sm font-medium text-down" role="alert">
              <app-icon name="warning" class="mt-0.5" />{{ e }}
            </p>
          }

          <div class="flex flex-wrap items-center gap-3 border-t border-line pt-5">
            <button type="submit" class="btn-primary" [disabled]="f().submitting()">
              <app-icon name="flask" [size]="16" />{{ f().submitting() ? 'Enviando…' : 'Enviar cotação' }}
            </button>
          </div>
        </form>

        @if (sent().length) {
          <section class="mt-6" aria-labelledby="sent-title">
            <h2 id="sent-title" class="eyebrow">Enviadas nesta sessão</h2>
            <ul class="card mt-2 divide-y divide-line" aria-live="polite">
              @for (q of sent(); track q.quoteId) {
                <li class="flex flex-wrap items-center gap-x-3 gap-y-1 px-4 py-3 text-sm tabular-nums">
                  <span class="font-mono font-semibold">{{ q.asset }}</span>
                  <span class="font-semibold">{{ money(q.price) }}</span>
                  <span class="text-ink-3">anterior {{ q.previousPrice === null ? '—' : money(q.previousPrice) }}</span>
                  <span class="ml-auto flex items-center gap-2 text-ink-3"><time [attr.datetime]="q.timestamp">{{ time(q.timestamp) }}</time><app-source-badge [source]="q.source" /></span>
                </li>
              }
            </ul>
          </section>
        }
      }
      </div>
      </div>
    </div>
  `,
})
export class Simulate {
  private readonly http = inject(HttpClient);
  private readonly market = inject(MarketService);
  private readonly toast = inject(ToastService);
  protected readonly subs = inject(SubscriptionsService);

  /** ?ativo=PETR4 preselects the asset. */
  readonly ativo = input<string>();

  protected readonly money = formatBRL;
  protected readonly target = formatTarget;
  protected readonly time = formatTime;
  protected readonly abs = Math.abs;
  protected readonly steps = [-5, -1, 1, 5];

  // Starts on ?ativo= when monitored; reset only when the monitored assets change. The price comes from the effect.
  protected readonly model = linkedSignal<SimModel>(() => {
    const assets = this.subs.assets();
    const wanted = this.ativo()?.toUpperCase();
    return { asset: wanted && assets.includes(wanted) ? wanted : (assets[0] ?? ''), price: null };
  });
  protected readonly f = form(this.model, (p) => {
    required(p.asset, { message: 'Escolha um ativo.' });
    validate(p.price, ({ value }) => (empty(value()) ? { kind: 'required', message: 'Informe o preço.' } : undefined));
    min(p.price, 0.01, { message: 'O preço precisa ser maior que zero.' });
    max(p.price, 1_000_000, { message: 'O preço pode ser no máximo R$ 1.000.000.' });
  });
  protected readonly submitted = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly sent = signal<Quote[]>([]);

  protected readonly current = computed(() => this.market.quotes()[this.model().asset]);
  protected readonly targets = computed(() => {
    const asset = this.model().asset;
    const price = this.current()?.price;
    return this.subs.price().filter((s) => s.asset === asset).map((s) => {
      let hint = 'Sem cotação atual.';
      if (price !== undefined) {
        const d = distanceToTarget(price, s.targetPrice);
        const onFiringSide = s.rule === 'gte' ? d.direction !== 'below' : d.direction !== 'above';
        hint = onFiringSide
          ? `Já ${s.rule === 'gte' ? 'no alvo ou acima' : 'no alvo ou abaixo'}: envie primeiro um valor do outro lado.`
          : `Preço atual ${d.text}.`;
      }
      return { ...s, hint };
    });
  });

  constructor() {
    // Choosing another asset fills in its current price; an empty, untouched price is filled once a quote is known.
    let lastAsset = '';
    effect(() => {
      const asset = this.model().asset;
      const live = this.market.quotes()[asset]?.price;
      untracked(() => {
        const changed = asset !== lastAsset;
        lastAsset = asset;
        if (live === undefined) return;
        if (changed || (empty(this.model().price) && !this.f.price().dirty()))
          this.model.update((m) => ({ ...m, price: live }));
      });
    });
  }

  protected err(field: { touched(): boolean; errors(): readonly { message?: string }[] }): string | null {
    return field.touched() || this.submitted() ? (field.errors()[0]?.message ?? null) : null;
  }

  protected setPrice(value: number): void {
    this.model.update((m) => ({ ...m, price: round2(value) }));
  }

  protected async send(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    this.formError.set(null);
    await submit(this.f, {
      action: async () => {
        const { asset, price } = this.model();
        try {
          const quote = await firstValueFrom(this.http.post<Quote>('/api/quotes/simulate', { asset, price }));
          this.sent.update((list) => [quote, ...list].slice(0, 10));
          this.toast.show(`Cotação manual enviada: ${quote.asset} ${formatBRL(quote.price)}.`);
          return undefined;
        } catch (err) {
          const fields = fieldErrors(err);
          if (fields['asset']) return [{ fieldTree: this.f.asset, kind: 'server', message: fields['asset'] }];
          if (fields['price']) return [{ fieldTree: this.f.price, kind: 'server', message: fields['price'] }];
          this.formError.set(errorMessage(err));
          return undefined;
        }
      },
      onInvalid: () => focusFirstInvalid(),
    });
  }
}
