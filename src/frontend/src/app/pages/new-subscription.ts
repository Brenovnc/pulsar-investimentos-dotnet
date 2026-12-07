import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { FormField, form, max, min, required, submit, validate } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { errorMessage, fieldErrors } from '../core/api-errors';
import { ConfigService } from '../core/config.service';
import {
  PATTERN_INFO, TICKER, distanceToTarget, formatBRL, formatDuration, normalizeTicker, ruleSatisfied,
} from '../core/format';
import { MarketService } from '../core/market.service';
import { PatternKind, PriceRule } from '../core/models';
import { SubscriptionsService } from '../core/subscriptions.service';
import { ToastService } from '../core/toast.service';
import { Icon } from '../shared/icon';
import { focusFirstInvalid } from './auth-page';

interface PriceModel {
  asset: string;
  rule: PriceRule;
  targetPrice: number | null;
}

interface PatternModel {
  asset: string;
  pattern: PatternKind;
  count: number | null;
  pct: number | null;
  windowSecs: number | null;
}

type FieldLike = { touched(): boolean; errors(): readonly { message?: string }[] };

const empty = (v: number | null) => v === null || Number.isNaN(v);
const tickerError = (value: string) =>
  value.trim() && !TICKER.test(normalizeTicker(value))
    ? { kind: 'ticker', message: 'Use um código da B3, como PETR4 ou BOVA11.' }
    : undefined;

@Component({
  selector: 'app-new-subscription',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormField, RouterLink, Icon],
  template: `
    <div class="page">
      <a routerLink="/" class="inline-flex items-center gap-1 text-sm font-medium text-ink-2 hover:text-ink">
        <app-icon name="chevronLeft" [size]="16" />Painel
      </a>
      <h1 class="mt-3 font-display text-3xl font-semibold tracking-tight">Nova assinatura</h1>
      <p class="mt-1 text-ink-2">Escolha o que deve gerar um alerta. Você pode ter várias assinaturas para o mesmo ativo.</p>

      <div class="page-columns mt-6">
      <div class="min-w-0">
      <div class="grid grid-cols-2 gap-1 rounded-xl border border-line bg-surface p-1" role="radiogroup" aria-label="Tipo de assinatura">
        @for (k of kinds; track k.value) {
          <label class="flex cursor-pointer items-center justify-center gap-2 rounded-lg px-3 py-2.5 text-sm font-semibold transition-colors has-checked:bg-night has-checked:text-white has-focus-visible:outline-3 has-focus-visible:outline-brand"
            [class.text-ink-2]="kind() !== k.value">
            <input type="radio" name="kind" class="sr-only" [value]="k.value" [checked]="kind() === k.value" (change)="kind.set(k.value)" />
            <app-icon [name]="k.icon" [size]="16" />{{ k.label }}
          </label>
        }
      </div>

      @if (kind() === 'price') {
        <form class="card mt-6 space-y-6 p-5 sm:p-7" (submit)="savePrice($event)" novalidate aria-labelledby="price-form-title">
          <div>
            <h2 id="price-form-title" class="font-display text-xl font-semibold">Alvo de preço</h2>
            <p class="mt-1 text-sm text-ink-2">
              O alerta dispara quando o preço <strong>cruza</strong> o alvo: a cotação anterior estava do outro lado e a atual
              atende à regra. Ele volta a disparar a cada novo cruzamento.
            </p>
          @if (subscriptions.priceUsage(); as u) {
            <p class="mt-3 text-sm font-semibold" [class.text-down]="u.full" [class.text-ink-2]="!u.full" role="status">
              Você usa {{ u.used }} de {{ u.limit }} {{ u.limit === 1 ? 'alvo de preço' : 'alvos de preço' }}.
              @if (u.full) { Limite atingido: exclua um alvo no painel para criar outro. }
            </p>
          }
          </div>

          <div class="grid gap-5 sm:grid-cols-2">
            <div>
              <label for="p-asset" class="field-label">Ativo</label>
              <input id="p-asset" class="input font-mono uppercase" autocomplete="off" spellcheck="false" placeholder="PETR4"
                [formField]="pf.asset" [attr.aria-invalid]="!!err(pf.asset())"
                [attr.aria-describedby]="err(pf.asset()) ? 'p-asset-error' : 'p-asset-hint'" />
              @if (err(pf.asset()); as e) {
                <p id="p-asset-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              } @else {
                <p id="p-asset-hint" class="field-hint">Código da B3, como PETR4, VALE3 ou BOVA11.</p>
              }
            </div>

            <div>
              <label for="p-target" class="field-label">Preço-alvo</label>
              <div class="relative">
                <span class="pointer-events-none absolute inset-y-0 left-3 flex items-center text-ink-3" aria-hidden="true">R$</span>
                <input id="p-target" type="number" inputmode="decimal" step="0.01" class="input pl-10 tabular-nums"
                  placeholder="40,00" [formField]="pf.targetPrice" [attr.aria-invalid]="!!err(pf.targetPrice())"
                  [attr.aria-describedby]="err(pf.targetPrice()) ? 'p-target-error' : null" />
              </div>
              @if (err(pf.targetPrice()); as e) {
                <p id="p-target-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              }
            </div>
          </div>

          <fieldset>
            <legend class="field-label">Avisar quando o preço</legend>
            <div class="grid gap-3 sm:grid-cols-2">
              @for (r of rules; track r.value) {
                <label class="flex cursor-pointer gap-3 rounded-xl border border-line-strong p-4 has-checked:border-brand has-checked:bg-brand-soft has-checked:ring-1 has-checked:ring-brand">
                  <input type="radio" class="mt-1 size-4 accent-brand" [value]="r.value" [formField]="pf.rule" />
                  <span>
                    <span class="flex items-center gap-1.5 font-semibold"><app-icon [name]="r.icon" [size]="16" />{{ r.label }}</span>
                    <span class="mt-0.5 block text-sm text-ink-2">{{ r.help }}</span>
                  </span>
                </label>
              }
            </div>
          </fieldset>

          @if (pricePreview(); as p) {
            <p class="flex gap-2 rounded-lg border border-line bg-paper px-3 py-2.5 text-sm text-ink-2" role="status">
              <app-icon name="info" [size]="16" class="mt-0.5 text-brand" />
              <span>{{ p }}</span>
            </p>
          }

          @if (priceError(); as e) {
            <p class="flex gap-2 rounded-lg border border-down/30 bg-down-soft p-3 text-sm font-medium text-down" role="alert">
              <app-icon name="warning" class="mt-0.5" />{{ e }}
            </p>
          }

          <div class="flex flex-wrap gap-3 border-t border-line pt-5">
            <button type="submit" class="btn-primary" [disabled]="pf().submitting() || !!subscriptions.priceUsage()?.full">
              {{ pf().submitting() ? 'Criando…' : 'Criar alvo de preço' }}
            </button>
            <a routerLink="/" class="btn-ghost">Cancelar</a>
          </div>
          @if (pf().submitting()) {
            <p class="text-sm text-ink-3" role="status">Publicando a Pulsar Function desta assinatura; pode levar alguns segundos.</p>
          }
        </form>
      } @else {
        <form class="card mt-6 space-y-6 p-5 sm:p-7" (submit)="savePattern($event)" novalidate aria-labelledby="pattern-form-title">
          <div>
            <h2 id="pattern-form-title" class="font-display text-xl font-semibold">Padrão temporal</h2>
            <p class="mt-1 text-sm text-ink-2">
              Olha a sequência de cotações, não um valor isolado. Dispara na cotação que completa o padrão e só volta a
              disparar depois que ele se desfaz.
            </p>
          @if (subscriptions.patternUsage(); as u) {
            <p class="mt-3 text-sm font-semibold" [class.text-down]="u.full" [class.text-ink-2]="!u.full" role="status">
              Você usa {{ u.used }} de {{ u.limit }} {{ u.limit === 1 ? 'padrão' : 'padrões' }}.
              @if (u.full) { Limite atingido: exclua um padrão no painel para criar outro. }
            </p>
          }
          </div>

          <div class="sm:max-w-xs">
            <label for="c-asset" class="field-label">Ativo</label>
            <input id="c-asset" class="input font-mono uppercase" autocomplete="off" spellcheck="false" placeholder="VALE3"
              [formField]="cf.asset" [attr.aria-invalid]="!!err(cf.asset())"
              [attr.aria-describedby]="err(cf.asset()) ? 'c-asset-error' : 'c-asset-hint'" />
            @if (err(cf.asset()); as e) {
              <p id="c-asset-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
            } @else {
              <p id="c-asset-hint" class="field-hint">Código da B3, como PETR4, VALE3 ou BOVA11.</p>
            }
          </div>

          <fieldset>
            <legend class="field-label">Padrão</legend>
            <div class="grid gap-3">
              @for (p of patterns; track p.value) {
                <label class="flex cursor-pointer gap-3 rounded-xl border border-line-strong p-4 has-checked:border-brand has-checked:bg-brand-soft has-checked:ring-1 has-checked:ring-brand">
                  <input type="radio" class="mt-1 size-4 accent-brand" [value]="p.value" [formField]="cf.pattern" />
                  <span>
                    <span class="block font-semibold">{{ p.info.label }}</span>
                    <span class="mt-0.5 block text-sm text-ink-2">{{ p.info.explain }}</span>
                  </span>
                </label>
              }
            </div>
          </fieldset>

          @if (patternModel().pattern !== 'percent_drop') {
            <div class="sm:max-w-xs">
              <label for="c-count" class="field-label">
                Quantas {{ patternModel().pattern === 'consecutive_drops' ? 'quedas' : 'altas' }} seguidas
              </label>
              <input id="c-count" type="number" inputmode="numeric" step="1" class="input tabular-nums"
                [formField]="cf.count" [attr.aria-invalid]="!!err(cf.count())"
                [attr.aria-describedby]="err(cf.count()) ? 'c-count-error' : 'c-count-hint'" />
              @if (err(cf.count()); as e) {
                <p id="c-count-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              } @else {
                <p id="c-count-hint" class="field-hint">De 2 a 20. Com 3, são precisas 4 cotações, cada uma {{ patternModel().pattern === 'consecutive_drops' ? 'menor' : 'maior' }} que a anterior.</p>
              }
            </div>
          } @else {
            <div class="grid gap-5 sm:grid-cols-2">
              <div>
                <label for="c-pct" class="field-label">Queda mínima</label>
                <div class="relative">
                  <input id="c-pct" type="number" inputmode="decimal" step="0.01" class="input pr-9 tabular-nums"
                    [formField]="cf.pct" [attr.aria-invalid]="!!err(cf.pct())"
                    [attr.aria-describedby]="err(cf.pct()) ? 'c-pct-error' : 'c-pct-hint'" />
                  <span class="pointer-events-none absolute inset-y-0 right-3 flex items-center text-ink-3" aria-hidden="true">%</span>
                </div>
                @if (err(cf.pct()); as e) {
                  <p id="c-pct-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
                } @else {
                  <p id="c-pct-hint" class="field-hint">Em relação ao primeiro preço da janela.</p>
                }
              </div>
              <div>
                <label for="c-window" class="field-label">Janela (segundos)</label>
                <input id="c-window" type="number" inputmode="numeric" step="1" class="input tabular-nums"
                  [formField]="cf.windowSecs" [attr.aria-invalid]="!!err(cf.windowSecs())"
                  [attr.aria-describedby]="err(cf.windowSecs()) ? 'c-window-error' : 'c-window-hint'" />
                @if (err(cf.windowSecs()); as e) {
                  <p id="c-window-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
                } @else {
                  <p id="c-window-hint" class="field-hint">De 10 s a 24 h.@if (windowText(); as w) { <span class="font-semibold text-ink-2">= {{ w }}</span> }</p>
                }
              </div>
            </div>
          }

          @if (patternError(); as e) {
            <p class="flex gap-2 rounded-lg border border-down/30 bg-down-soft p-3 text-sm font-medium text-down" role="alert">
              <app-icon name="warning" class="mt-0.5" />{{ e }}
            </p>
          }

          <div class="flex flex-wrap gap-3 border-t border-line pt-5">
            <button type="submit" class="btn-primary" [disabled]="cf().submitting() || !!subscriptions.patternUsage()?.full">
              {{ cf().submitting() ? 'Criando…' : 'Criar padrão' }}
            </button>
            <a routerLink="/" class="btn-ghost">Cancelar</a>
          </div>
        </form>
      }
      </div>

      <aside class="card p-5" aria-labelledby="how-title">
        <h2 id="how-title" class="flex items-center gap-2 font-display text-base font-semibold">
          <app-icon name="info" [size]="16" class="text-brand" />Depois de criar
        </h2>
        <ol class="mt-3 space-y-3 text-sm text-ink-2">
          <li class="flex gap-3">
            <span class="flex size-6 shrink-0 items-center justify-center rounded-full bg-night text-xs font-bold text-signal">1</span>
            <span>
              @if (kind() === 'price') { A API implanta uma Pulsar Function só para este alvo; leva alguns segundos. }
              @else { O worker de padrões passa a acompanhar a sequência de cotações do ativo. }
            </span>
          </li>
          <li class="flex gap-3">
            <span class="flex size-6 shrink-0 items-center justify-center rounded-full bg-night text-xs font-bold text-signal">2</span>
            <span>O ativo passa a ser consultado, numa única rotina para todos que o monitoram, e o preço aparece ao vivo no painel.</span>
          </li>
          <li class="flex gap-3">
            <span class="flex size-6 shrink-0 items-center justify-center rounded-full bg-night text-xs font-bold text-signal">3</span>
            <span>Quando a regra for atendida, o alerta chega na hora no painel e por e-mail, conforme as suas configurações.</span>
          </li>
        </ol>
        @if (config.quoteSimulation()) {
          <p class="mt-4 border-t border-line pt-4 text-sm text-ink-2">
            Para não esperar o mercado, use <a routerLink="/simular" class="link">Simular cotação</a> depois de criar.
          </p>
        }
      </aside>
      </div>
    </div>
  `,
})
export class NewSubscription {
  protected readonly subscriptions = inject(SubscriptionsService);
  protected readonly config = inject(ConfigService);
  private readonly market = inject(MarketService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  /** ?tipo=padrao opens the pattern form. */
  readonly tipo = input<string>();
  protected readonly kind = linkedSignal<'price' | 'pattern'>(() => (this.tipo() === 'padrao' ? 'pattern' : 'price'));

  protected readonly kinds = [
    { value: 'price' as const, label: 'Alvo de preço', icon: 'target' as const },
    { value: 'pattern' as const, label: 'Padrão temporal', icon: 'wave' as const },
  ];
  protected readonly rules = [
    { value: 'gte' as const, label: 'Subir até o alvo', help: 'Preço maior ou igual ao alvo (≥), vindo de baixo.', icon: 'up' as const },
    { value: 'lte' as const, label: 'Cair até o alvo', help: 'Preço menor ou igual ao alvo (≤), vindo de cima.', icon: 'down' as const },
  ];
  protected readonly patterns = (Object.keys(PATTERN_INFO) as PatternKind[]).map((value) => ({ value, info: PATTERN_INFO[value] }));

  // ---- Price form ----
  protected readonly priceModel = signal<PriceModel>({ asset: '', rule: 'gte', targetPrice: null });
  protected readonly pf = form(this.priceModel, (p) => {
    required(p.asset, { message: 'Informe o código do ativo.' });
    validate(p.asset, ({ value }) => tickerError(value()));
    validate(p.targetPrice, ({ value }) => (empty(value()) ? { kind: 'required', message: 'Informe o preço-alvo.' } : undefined));
    min(p.targetPrice, 0.01, { message: 'O alvo precisa ser maior que zero.' });
    max(p.targetPrice, 1_000_000, { message: 'O alvo pode ser no máximo R$ 1.000.000.' });
  });
  protected readonly priceSubmitted = signal(false);
  protected readonly priceError = signal<string | null>(null);

  /** With a known price for the asset: where it is now and whether the rule already holds. */
  protected readonly pricePreview = computed(() => {
    const { asset, rule, targetPrice } = this.priceModel();
    const quote = this.market.quotes()[normalizeTicker(asset)];
    if (!quote) return null;
    const now = `Preço atual de ${quote.asset}: ${formatBRL(quote.price)}`;
    if (empty(targetPrice) || targetPrice! <= 0) return `${now}.`;
    const distance = distanceToTarget(quote.price, targetPrice!).text;
    return ruleSatisfied(rule, quote.price, targetPrice!)
      ? `${now}, ${distance}. A regra já é atendida agora: o primeiro alerta sai no próximo cruzamento.`
      : `${now}, ${distance}.`;
  });

  // ---- Pattern form ----
  protected readonly patternModel = signal<PatternModel>({
    asset: '', pattern: 'consecutive_drops', count: 3, pct: 2, windowSecs: 300,
  });
  protected readonly cf = form(this.patternModel, (p) => {
    required(p.asset, { message: 'Informe o código do ativo.' });
    validate(p.asset, ({ value }) => tickerError(value()));
    validate(p.count, ({ value, valueOf }) => {
      if (valueOf(p.pattern) === 'percent_drop') return undefined;
      const v = value();
      return empty(v) || !Number.isInteger(v) || v! < 2 || v! > 20
        ? { kind: 'range', message: 'Escolha um número inteiro de 2 a 20.' }
        : undefined;
    });
    validate(p.pct, ({ value, valueOf }) => {
      if (valueOf(p.pattern) !== 'percent_drop') return undefined;
      const v = value();
      return empty(v) || v! <= 0 || v! > 100 ? { kind: 'range', message: 'Informe uma queda maior que 0% e até 100%.' } : undefined;
    });
    validate(p.windowSecs, ({ value, valueOf }) => {
      if (valueOf(p.pattern) !== 'percent_drop') return undefined;
      const v = value();
      return empty(v) || !Number.isInteger(v) || v! < 10 || v! > 86_400
        ? { kind: 'range', message: 'Informe de 10 a 86.400 segundos (24 h).' }
        : undefined;
    });
  });
  protected readonly patternSubmitted = signal(false);
  protected readonly patternError = signal<string | null>(null);
  protected readonly windowText = computed(() => {
    const v = this.patternModel().windowSecs;
    return !empty(v) && Number.isInteger(v) && v! >= 60 ? formatDuration(v!) : null;
  });

  protected err(field: FieldLike): string | null {
    const submitted = this.kind() === 'price' ? this.priceSubmitted() : this.patternSubmitted();
    return field.touched() || submitted ? (field.errors()[0]?.message ?? null) : null;
  }

  protected async savePrice(event: Event): Promise<void> {
    event.preventDefault();
    this.priceSubmitted.set(true);
    this.priceError.set(null);
    await submit(this.pf, {
      action: async () => {
        const { asset, rule, targetPrice } = this.priceModel();
        try {
          const created = await this.subscriptions.createPrice({ asset: normalizeTicker(asset), rule, targetPrice: targetPrice! });
          this.toast.show(`Alvo criado: ${created.asset} ${rule === 'gte' ? '≥' : '≤'} ${formatBRL(created.targetPrice)}.`);
          await this.router.navigateByUrl('/');
          return undefined;
        } catch (err) {
          const fields = fieldErrors(err);
          if (fields['asset']) return [{ fieldTree: this.pf.asset, kind: 'server', message: fields['asset'] }];
          if (fields['targetPrice']) return [{ fieldTree: this.pf.targetPrice, kind: 'server', message: fields['targetPrice'] }];
          this.priceError.set(errorMessage(err));
          return undefined;
        }
      },
      onInvalid: () => focusFirstInvalid(),
    });
  }

  protected async savePattern(event: Event): Promise<void> {
    event.preventDefault();
    this.patternSubmitted.set(true);
    this.patternError.set(null);
    await submit(this.cf, {
      action: async () => {
        const m = this.patternModel();
        // The API rejects parameters the pattern does not use.
        const params = m.pattern === 'percent_drop' ? { pct: m.pct!, windowSecs: m.windowSecs! } : { count: m.count! };
        try {
          const created = await this.subscriptions.createPattern({ asset: normalizeTicker(m.asset), pattern: m.pattern, ...params });
          this.toast.show(`Padrão criado: ${created.asset}, ${PATTERN_INFO[created.pattern].label.toLowerCase()}.`);
          await this.router.navigateByUrl('/');
          return undefined;
        } catch (err) {
          const fields = fieldErrors(err);
          const errors = (['asset', 'count', 'pct', 'windowSecs'] as const)
            .filter((k) => fields[k])
            .map((k) => ({ fieldTree: this.cf[k], kind: 'server', message: fields[k] }));
          if (errors.length) return errors;
          this.patternError.set(errorMessage(err));
          return undefined;
        }
      },
      onInvalid: () => focusFirstInvalid(),
    });
  }
}
