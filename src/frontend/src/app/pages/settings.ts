import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormField, disabled, form, submit } from '@angular/forms/signals';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../core/api-errors';
import { AuthService } from '../core/auth.service';
import { EmailFrequency, EmailPreferences } from '../core/models';
import { Icon } from '../shared/icon';

const SAVED_VISIBLE_MS = 4000;

@Component({
  selector: 'app-settings',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormField, Icon],
  template: `
    <div class="page">
      <h1 class="font-display text-3xl font-semibold tracking-tight">Configurações</h1>
      <p class="mt-1 text-ink-2">Como você quer receber os alertas fora da tela.</p>

      <div class="page-columns mt-6">
      <div class="min-w-0">
      @if (state() === 'loading') {
        <div class="card h-64 animate-pulse" aria-busy="true" aria-label="Carregando preferências"></div>
      } @else if (state() === 'error') {
        <div class="card flex flex-col items-start gap-3 p-6" role="alert">
          <p class="font-semibold">Não foi possível carregar suas preferências.</p>
          <button type="button" class="btn-secondary" (click)="load()"><app-icon name="refresh" [size]="16" />Tentar de novo</button>
        </div>
      } @else {
        <form class="card divide-y divide-line" (submit)="save($event)" novalidate aria-labelledby="email-title">
          <div class="p-5 sm:p-7">
            <h2 id="email-title" class="flex items-center gap-2 font-display text-xl font-semibold">
              <app-icon name="mail" [size]="20" />Alertas por e-mail
            </h2>
            @if (auth.user()?.emailConfirmed === false) {
              <p class="mt-3 flex gap-2 rounded-lg border border-warn-line bg-warn-soft px-3 py-2 text-sm text-warn">
                <app-icon name="warning" [size]="16" class="mt-0.5" />
                Seu e-mail ainda não foi confirmado: nenhum e-mail de alerta é enviado até lá. Use "Reenviar e-mail" no aviso do topo.
              </p>
            }

            <label class="mt-5 flex cursor-pointer items-start justify-between gap-6">
              <span>
                <span class="block font-semibold">Receber alertas por e-mail</span>
                <span class="mt-0.5 block text-sm text-ink-2">Enviados para {{ auth.user()?.email }}. Os alertas na tela continuam de qualquer forma.</span>
              </span>
              <!-- A checkbox styled as a switch: keyboard and screen readers treat it as one. -->
              <span class="relative mt-1 inline-flex shrink-0">
                <input type="checkbox" role="switch" class="peer sr-only" [formField]="f.enabled" />
                <span class="h-7 w-12 rounded-full border border-line-strong bg-paper transition-colors peer-checked:border-brand peer-checked:bg-brand peer-focus-visible:outline-3 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-brand"></span>
                <span class="absolute top-1 left-1 flex size-5 items-center justify-center rounded-full bg-surface shadow ring-1 ring-line-strong transition-transform peer-checked:translate-x-5 peer-checked:ring-brand">
                  @if (model().enabled) { <app-icon name="check" [size]="12" [strokeWidth]="3" class="text-brand" /> }
                </span>
              </span>
            </label>
          </div>

          <fieldset class="p-5 sm:p-7" [attr.aria-disabled]="!model().enabled">
            <legend class="sr-only">Frequência</legend>
            <p class="font-semibold" aria-hidden="true">Frequência</p>
            <p class="mt-0.5 text-sm text-ink-2">
              @if (model().enabled) { Vale para os alertas que chegarem daqui em diante. }
              @else { Ligue os e-mails para escolher a frequência. }
            </p>
            <div class="mt-4 grid gap-3 sm:grid-cols-3">
              @for (o of options; track o.value) {
                <label class="flex cursor-pointer gap-3 rounded-xl border border-line-strong p-4 has-checked:border-brand has-checked:bg-brand-soft has-checked:ring-1 has-checked:ring-brand has-disabled:cursor-not-allowed has-disabled:opacity-55">
                  <input type="radio" class="mt-1 size-4 accent-brand" [value]="o.value" [formField]="f.frequency" />
                  <span>
                    <span class="block font-semibold">{{ o.label }}</span>
                    <span class="mt-0.5 block text-sm text-ink-2">{{ o.help }}</span>
                  </span>
                </label>
              }
            </div>
          </fieldset>

          <div class="flex flex-wrap items-center gap-x-4 gap-y-2 p-5 sm:px-7">
            <!-- Disabled with nothing to save, and the reason right beside it. -->
            <button type="submit" class="btn-primary" [disabled]="f().submitting() || !changed()" aria-describedby="save-state">
              {{ f().submitting() ? 'Salvando…' : 'Salvar preferências' }}
            </button>
            <p id="save-state" class="text-sm" aria-live="polite">
              @if (changed()) {
                <span class="text-ink-2">Alterações não salvas</span>
              } @else if (justSaved()) {
                <span class="flex items-center gap-1.5 font-semibold text-up"><app-icon name="check" [size]="16" [strokeWidth]="2.5" />Salvo</span>
              } @else {
                <span class="text-ink-3">Nenhuma alteração</span>
              }
            </p>
            @if (formError(); as e) {
              <p class="flex basis-full items-center gap-1.5 text-sm font-medium text-down" role="alert"><app-icon name="warning" [size]="16" />{{ e }}</p>
            }
          </div>
        </form>
      }
      </div>

      <section class="card p-5" aria-labelledby="account-title">
        <h2 id="account-title" class="font-display text-lg font-semibold">Conta</h2>
        <p class="mt-1 truncate text-sm font-medium" [title]="auth.user()?.email ?? ''">{{ auth.user()?.email }}</p>
        <p class="mt-1 text-sm">
          @if (auth.user()?.emailConfirmed) { <span class="inline-flex items-center gap-1 text-up"><app-icon name="check" [size]="14" />E-mail confirmado</span> }
          @else { <span class="inline-flex items-center gap-1 text-warn"><app-icon name="warning" [size]="14" />E-mail não confirmado</span> }
        </p>
        <button type="button" class="btn-secondary mt-4" (click)="auth.logout()"><app-icon name="logout" [size]="16" />Sair</button>
      </section>
      </div>
    </div>
  `,
})
export class Settings {
  private readonly http = inject(HttpClient);
  protected readonly auth = inject(AuthService);

  protected readonly options: { value: EmailFrequency; label: string; help: string }[] = [
    { value: 'immediate', label: 'Imediato', help: 'Um e-mail por alerta, assim que ele acontece.' },
    { value: 'hourly', label: 'Por hora', help: 'Um resumo com os alertas da última hora.' },
    { value: 'daily', label: 'Diário', help: 'Um resumo por dia com os alertas das últimas 24 horas.' },
  ];

  protected readonly state = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly formError = signal<string | null>(null);
  protected readonly justSaved = signal(false);
  private savedTimer?: ReturnType<typeof setTimeout>;
  protected readonly model = signal<EmailPreferences>({ enabled: true, frequency: 'immediate' });
  protected readonly f = form(this.model, (p) => {
    disabled(p.frequency, ({ valueOf }) => !valueOf(p.enabled));
  });
  /** What the server has; turning a switch on and off again is "no change". */
  private readonly saved = signal<EmailPreferences>(this.model());
  protected readonly changed = computed(
    () => this.model().enabled !== this.saved().enabled || this.model().frequency !== this.saved().frequency,
  );

  constructor() {
    void this.load();
    inject(DestroyRef).onDestroy(() => clearTimeout(this.savedTimer));
  }

  protected async load(): Promise<void> {
    this.state.set('loading');
    try {
      this.applySaved(await firstValueFrom(this.http.get<EmailPreferences>('/api/preferences/email')));
      this.state.set('ready');
    } catch {
      this.state.set('error');
    }
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    this.formError.set(null);
    await submit(this.f, {
      action: async () => {
        try {
          this.applySaved(await firstValueFrom(this.http.put<EmailPreferences>('/api/preferences/email', this.model())));
          this.justSaved.set(true);
          clearTimeout(this.savedTimer);
          this.savedTimer = setTimeout(() => this.justSaved.set(false), SAVED_VISIBLE_MS);
        } catch (err) {
          this.formError.set(errorMessage(err, 'Não foi possível salvar. Tente de novo.'));
        }
        return undefined;
      },
    });
  }

  private applySaved(prefs: EmailPreferences): void {
    this.saved.set(prefs);
    this.model.set(prefs);
    this.f().reset();
  }
}
