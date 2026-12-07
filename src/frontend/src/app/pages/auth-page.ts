import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormField, email, form, minLength, required, submit } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { errorMessage, fieldErrors } from '../core/api-errors';
import { AuthService } from '../core/auth.service';
import { Icon } from '../shared/icon';

interface Credentials {
  email: string;
  password: string;
}

/** "Entrar" and "Criar conta": same form, different action. */
@Component({
  selector: 'app-auth-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormField, RouterLink, Icon],
  template: `
    <div class="grid min-h-dvh lg:grid-cols-[minmax(0,5fr)_minmax(0,6fr)]">
      <!-- Brand panel: what the product does, in three lines. -->
      <section class="on-dark relative hidden overflow-hidden bg-night p-12 text-white lg:flex lg:flex-col" aria-label="Sobre o Pulsar">
        <div class="flex items-center gap-2.5">
          <svg width="32" height="32" viewBox="0 0 32 32" aria-hidden="true">
            <rect width="32" height="32" rx="7" fill="#23262e" />
            <path d="M4 17h6l3-8 5 15 3-7h7" fill="none" stroke="#c8f169" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round" />
          </svg>
          <span class="font-display text-lg font-semibold">Pulsar <span class="font-normal text-white/70">Investimentos</span></span>
        </div>
        <div class="my-auto max-w-md">
          <p class="eyebrow text-signal!">B3 · tempo real</p>
          <h2 class="mt-3 font-display text-4xl leading-tight font-semibold tracking-tight">
            Seu alvo foi cruzado? Você fica sabendo na hora.
          </h2>
          <ul class="mt-10 space-y-6 text-white/80">
            <li class="flex gap-4">
              <app-icon name="target" [size]="22" class="mt-0.5 text-signal" />
              <span><strong class="block text-white">Alvos de preço</strong>Um alerta a cada cruzamento do valor que você escolheu.</span>
            </li>
            <li class="flex gap-4">
              <app-icon name="wave" [size]="22" class="mt-0.5 text-signal" />
              <span><strong class="block text-white">Padrões temporais</strong>Quedas ou altas seguidas e quedas percentuais numa janela.</span>
            </li>
            <li class="flex gap-4">
              <app-icon name="bell" [size]="22" class="mt-0.5 text-signal" />
              <span><strong class="block text-white">Na tela e por e-mail</strong>Alertas ao vivo no painel e e-mails imediatos ou em resumo.</span>
            </li>
          </ul>
        </div>
        <p class="text-sm text-white/55">Projeto de portfólio: sistema distribuído orientado a eventos sobre Apache Pulsar.</p>
        <!-- Decorative price line. -->
        <svg class="pointer-events-none absolute -right-10 bottom-24 w-[120%] text-white/6" viewBox="0 0 400 100" aria-hidden="true">
          <path d="M0 70 L40 62 L70 75 L110 40 L150 52 L190 30 L230 45 L270 20 L310 35 L350 12 L400 22" fill="none" stroke="currentColor" stroke-width="3" />
        </svg>
      </section>

      <main class="flex items-center justify-center px-4 py-10 sm:px-8">
        <div class="w-full max-w-sm">
          <div class="mb-8 flex items-center gap-2.5 lg:hidden">
            <svg width="30" height="30" viewBox="0 0 32 32" aria-hidden="true">
              <rect width="32" height="32" rx="7" fill="#14161b" />
              <path d="M4 17h6l3-8 5 15 3-7h7" fill="none" stroke="#c8f169" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round" />
            </svg>
            <span class="font-display text-lg font-semibold">Pulsar <span class="font-normal text-ink-3">Investimentos</span></span>
          </div>

          <h1 class="font-display text-3xl font-semibold tracking-tight">{{ isLogin() ? 'Entrar' : 'Criar conta' }}</h1>
          <p class="mt-2 text-ink-2">
            @if (isLogin()) {
              Ainda não tem conta? <a routerLink="/criar-conta" class="link">Criar conta</a>
            } @else {
              Já tem conta? <a routerLink="/entrar" class="link">Entrar</a>
            }
          </p>

          @if (auth.confirmation() === 'ok') {
            <p class="mt-6 flex gap-2 rounded-lg border border-up/30 bg-up-soft p-3 text-sm font-medium text-up" role="status">
              <app-icon name="check" class="mt-0.5" />E-mail confirmado. Entre para continuar.
            </p>
          } @else if (auth.confirmation() === 'invalid') {
            <p class="mt-6 flex gap-2 rounded-lg border border-down/30 bg-down-soft p-3 text-sm font-medium text-down" role="status">
              <app-icon name="warning" class="mt-0.5" />Link de confirmação inválido ou vencido. Entre e use "Reenviar e-mail".
            </p>
          }
          @if (!auth.apiReachable()) {
            <p class="mt-6 flex gap-2 rounded-lg border border-warn-line bg-warn-soft p-3 text-sm text-warn" role="status">
              <app-icon name="warning" class="mt-0.5" />A API ainda não respondeu. Se o sistema acabou de subir, aguarde alguns segundos.
            </p>
          }

          <form class="mt-8 space-y-5" (submit)="onSubmit($event)" novalidate>
            <div>
              <label for="email" class="field-label">E-mail</label>
              <input id="email" type="email" class="input" autocomplete="email" inputmode="email" [formField]="f.email"
                [attr.aria-invalid]="!!err(f.email())" [attr.aria-describedby]="err(f.email()) ? 'email-error' : null" />
              @if (err(f.email()); as e) {
                <p id="email-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              }
            </div>

            <div>
              <label for="password" class="field-label">Senha</label>
              <input id="password" type="password" class="input" [formField]="f.password"
                [attr.autocomplete]="isLogin() ? 'current-password' : 'new-password'"
                [attr.aria-invalid]="!!err(f.password())"
                [attr.aria-describedby]="(err(f.password()) ? 'password-error ' : '') + (isLogin() ? '' : 'password-hint')" />
              @if (!isLogin()) {
                <p id="password-hint" class="field-hint">Pelo menos 8 caracteres.</p>
              }
              @if (err(f.password()); as e) {
                <p id="password-error" class="field-error"><app-icon name="warning" [size]="16" class="mt-0.5" />{{ e }}</p>
              }
            </div>

            @if (formError(); as e) {
              <p class="flex gap-2 rounded-lg border border-down/30 bg-down-soft p-3 text-sm font-medium text-down" role="alert">
                <app-icon name="warning" class="mt-0.5" />{{ e }}
              </p>
            }

            <button type="submit" class="btn-primary w-full" [disabled]="f().submitting()">
              @if (f().submitting()) { {{ isLogin() ? 'Entrando…' : 'Criando conta…' }} }
              @else { {{ isLogin() ? 'Entrar' : 'Criar conta' }} }
            </button>

            @if (!isLogin()) {
              <p class="text-sm text-ink-3">
                Depois de criar a conta, enviamos um link de confirmação. Você já pode usar o painel; os e-mails de alerta
                começam após a confirmação.
              </p>
            }
          </form>
        </div>
      </main>
    </div>
  `,
})
export class AuthPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  /** From the route data. */
  readonly mode = input<'login' | 'register'>('login');
  protected readonly isLogin = computed(() => this.mode() === 'login');

  private readonly model = signal<Credentials>({ email: '', password: '' });
  protected readonly f = form(this.model, (p) => {
    required(p.email, { message: 'Informe seu e-mail.' });
    email(p.email, { message: 'Informe um e-mail válido.' });
    required(p.password, { message: 'Informe sua senha.' });
    minLength(p.password, 8, {
      message: 'A senha precisa ter pelo menos 8 caracteres.',
      when: () => this.mode() === 'register',
    });
  });
  protected readonly submitted = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected err(field: { touched(): boolean; errors(): readonly { message?: string }[] }): string | null {
    return field.touched() || this.submitted() ? (field.errors()[0]?.message ?? null) : null;
  }

  protected async onSubmit(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    this.formError.set(null);
    await submit(this.f, {
      action: async () => {
        const { email, password } = this.model();
        try {
          if (this.isLogin()) await this.auth.login(email.trim(), password);
          else await this.auth.register(email.trim(), password);
          this.auth.confirmation.set(null);
          await this.router.navigateByUrl('/');
          return undefined;
        } catch (err) {
          const fields = fieldErrors(err);
          if (fields['email'] || fields['password']) {
            return [
              ...(fields['email'] ? [{ fieldTree: this.f.email, kind: 'server', message: fields['email'] }] : []),
              ...(fields['password'] ? [{ fieldTree: this.f.password, kind: 'server', message: fields['password'] }] : []),
            ];
          }
          this.formError.set(errorMessage(err));
          return undefined;
        }
      },
      onInvalid: () => focusFirstInvalid(),
    });
  }
}

/** Moves the keyboard focus to the first field with an error. */
export function focusFirstInvalid(): void {
  setTimeout(() => document.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus());
}
