import {
  ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, effect, inject, signal, viewChild,
} from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AlertsService } from '../core/alerts.service';
import { errorMessage } from '../core/api-errors';
import { AuthService } from '../core/auth.service';
import { formatTime, sourceLabel } from '../core/format';
import { MarketService } from '../core/market.service';
import { SubscriptionsService } from '../core/subscriptions.service';
import { Icon, IconName } from '../shared/icon';
import { LinkStatus } from './link-status';

/** The signed-in area: header with navigation and live-link state, system banners, the page. */
@Component({
  selector: 'app-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icon, LinkStatus],
  template: `
    <a href="#conteudo" class="skip-link">Pular para o conteúdo</a>

    <!-- One row at every width from 320 px: the labels that do not fit become screen-reader text, never a scrollbar. -->
    <header class="on-dark bg-night text-white">
      <div class="mx-auto flex h-14 max-w-6xl items-center gap-3 px-4 sm:h-16 sm:gap-5 sm:px-6">
        <a routerLink="/" class="flex shrink-0 items-center gap-2.5 rounded-md" aria-label="Pulsar Investimentos, ir para o painel">
          <svg width="28" height="28" viewBox="0 0 32 32" aria-hidden="true">
            <rect width="32" height="32" rx="7" fill="#23262e" />
            <path d="M4 17h6l3-8 5 15 3-7h7" fill="none" stroke="#c8f169" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round" />
          </svg>
          <span class="hidden font-display text-[1.05rem] leading-none font-semibold tracking-tight xl:inline" aria-hidden="true">
            Pulsar <span class="font-normal text-white/70">Investimentos</span>
          </span>
        </a>

        <nav aria-label="Principal">
          <ul class="flex items-center gap-1">
            @for (item of nav; track item.path) {
              <li>
                <a [routerLink]="item.path" routerLinkActive="bg-white/12 text-white after:bg-signal" ariaCurrentWhenActive="page"
                  [routerLinkActiveOptions]="{ exact: item.path === '/' }"
                  class="relative flex h-10 items-center justify-center gap-2 rounded-md px-3 text-sm font-medium whitespace-nowrap text-white/75 after:absolute after:inset-x-2 after:-bottom-px after:h-0.5 after:rounded-full hover:bg-white/8 hover:text-white max-md:w-10 max-md:px-0">
                  <app-icon [name]="item.icon" [size]="18" /><span class="max-md:sr-only">{{ item.label }}</span>
                </a>
              </li>
            }
          </ul>
        </nav>

        <div class="ml-auto flex shrink-0 items-center gap-2 sm:gap-3">
          <app-link-status />
          <span class="hidden h-5 w-px bg-white/20 sm:block" aria-hidden="true"></span>
          <span class="hidden max-w-40 truncate text-sm text-white/70 lg:block xl:max-w-56" [title]="email()">{{ email() }}</span>
          <button type="button" class="hidden h-10 items-center gap-1.5 rounded-md px-2.5 text-sm text-white/85 hover:bg-white/10 hover:text-white lg:flex"
            (click)="logout()">
            <app-icon name="logout" [size]="16" />Sair
          </button>
          <!-- Account menu of narrow screens, right below its button. Esc, a click outside or Tab past its last item
               close it; it follows the button in the tab order, so the keyboard reaches it with Tab. -->
          <div #accountMenu class="relative lg:hidden" (keydown.escape)="closeMenu(true)" (focusout)="onMenuFocusOut($event)">
            <button #menuButton type="button" class="flex size-10 items-center justify-center rounded-full hover:bg-white/10"
              [attr.aria-label]="'Conta de ' + email()" aria-controls="user-menu" [attr.aria-expanded]="menuOpen()"
              (click)="menuOpen.set(!menuOpen())">
              <span class="flex size-8 items-center justify-center rounded-full bg-night-2 text-sm font-semibold uppercase ring-1 ring-white/25" aria-hidden="true">
                {{ email().charAt(0) }}
              </span>
            </button>
            @if (menuOpen()) {
              <div id="user-menu" class="on-light absolute top-full right-0 z-30 mt-2 w-64 rounded-xl border border-line bg-surface p-2 text-ink shadow-lg">
                <p class="px-3 pt-2 pb-3 text-xs text-ink-3">
                  Conectado como
                  <span class="mt-0.5 block truncate text-sm font-semibold text-ink" [title]="email()">{{ email() }}</span>
                </p>
                <button type="button" class="flex min-h-10 w-full items-center gap-2 rounded-lg px-3 text-sm font-semibold hover:bg-paper" (click)="logout()">
                  <app-icon name="logout" [size]="16" />Sair
                </button>
              </div>
            }
          </div>
        </div>
      </div>
    </header>

    @if (market.failing().length) {
      <div class="border-b border-warn-line bg-warn-soft text-warn" role="status">
        <div class="mx-auto flex max-w-6xl items-start gap-3 px-4 py-3 text-sm sm:px-6">
          <app-icon name="warning" class="mt-0.5" />
          <div>
            <p class="font-semibold">
              A fonte de preços está falhando para {{ failingAssets() }}.
            </p>
            <p class="mt-0.5">
              Sem cotações novas desde {{ failingSince() }}. O ingestor tenta de novo sozinho; os alertas desses ativos voltam
              assim que as cotações forem retomadas.
              @if (failingError(); as e) { <span class="block truncate text-warn/90 sm:inline">Último erro: {{ e }}</span> }
            </p>
          </div>
        </div>
      </div>
    }

    @if (auth.confirmation() === 'ok') {
      <div class="border-b border-up/30 bg-up-soft text-up" role="status">
        <div class="mx-auto flex max-w-6xl items-center gap-3 px-4 py-3 text-sm sm:px-6">
          <app-icon name="check" />
          <p class="flex-1 font-semibold">E-mail confirmado. Você passa a receber os alertas por e-mail.</p>
          <button type="button" class="btn-ghost btn-sm text-up" (click)="auth.confirmation.set(null)">Fechar</button>
        </div>
      </div>
    } @else if (auth.user()?.emailConfirmed === false) {
      <div class="border-b border-line bg-surface" role="region" aria-label="Confirmação de e-mail">
        <div class="mx-auto flex max-w-6xl flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3 text-sm sm:px-6">
          <app-icon name="mail" class="text-brand" />
          <p class="min-w-0 flex-1 text-ink-2">
            @if (auth.confirmation() === 'invalid') {
              <strong class="text-down">O link de confirmação é inválido ou venceu.</strong>
            } @else {
              <strong class="text-ink">Confirme seu e-mail</strong>
            }
            para receber alertas por e-mail. Enviamos um link para <strong class="text-ink">{{ auth.user()?.email }}</strong>.
            Enquanto isso, o painel e os alertas na tela funcionam normalmente.
          </p>
          <div class="flex items-center gap-3" aria-live="polite">
            @switch (resend()) {
              @case ('sent') { <span class="flex items-center gap-1 font-semibold text-up"><app-icon name="check" [size]="16" />Enviado. Confira sua caixa de entrada.</span> }
              @case ('error') { <span class="font-semibold text-down">{{ resendError() }}</span> }
            }
            @if (resend() !== 'sent') {
              <button type="button" class="btn-secondary btn-sm" (click)="resendEmail()" [disabled]="resend() === 'sending'">
                {{ resend() === 'sending' ? 'Enviando…' : 'Reenviar e-mail' }}
              </button>
            }
          </div>
        </div>
      </div>
    }

    <main id="conteudo" tabindex="-1" class="outline-none">
      <router-outlet />
    </main>

    <div class="sr-only" aria-live="polite">{{ alerts.announcement() }}</div>
  `,
  host: { '(document:click)': 'onDocumentClick($event)' },
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly market = inject(MarketService);
  protected readonly alerts = inject(AlertsService);
  private readonly subscriptions = inject(SubscriptionsService);

  // "Nova assinatura" and "Simular cotação" are reached from the dashboard and the cards.
  protected readonly nav: { path: string; label: string; icon: IconName }[] = [
    { path: '/', label: 'Painel', icon: 'grid' },
    { path: '/alertas', label: 'Histórico', icon: 'bell' },
    { path: '/configuracoes', label: 'Configurações', icon: 'settings' },
  ];

  protected readonly email = computed(() => this.auth.user()?.email ?? '');

  protected readonly menuOpen = signal(false);
  private readonly accountMenu = viewChild.required<ElementRef<HTMLElement>>('accountMenu');
  private readonly menuButton = viewChild.required<ElementRef<HTMLButtonElement>>('menuButton');

  protected closeMenu(returnFocus = false): void {
    if (!this.menuOpen()) return;
    this.menuOpen.set(false);
    if (returnFocus) this.menuButton().nativeElement.focus();
  }

  protected onDocumentClick(event: MouseEvent): void {
    if (!this.accountMenu().nativeElement.contains(event.target as Node)) this.closeMenu();
  }

  protected onMenuFocusOut(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (next && !this.accountMenu().nativeElement.contains(next)) this.closeMenu();
  }

  protected readonly resend = signal<'idle' | 'sending' | 'sent' | 'error'>('idle');
  protected readonly resendError = signal('');

  protected readonly failingAssets = computed(() => {
    const failing = this.market.failing();
    const assets = failing.map((s) => s.asset).join(', ');
    return `${assets} (${sourceLabel(failing[0]?.source ?? '')})`;
  });
  protected readonly failingSince = computed(() => {
    const times = this.market.failing().map((s) => s.lastQuoteAt ?? s.failingSince).filter((t): t is string => !!t);
    return times.length ? formatTime(times.sort()[0]) : 'o início do monitoramento';
  });
  protected readonly failingError = computed(() => this.market.failing().find((s) => s.lastError)?.lastError ?? null);

  constructor() {
    void this.subscriptions.load();
    void this.market.start();
    if (this.auth.confirmation() === 'ok') void this.auth.refresh();

    // The only way out to the sign-in page: AuthService confirmed with /api/auth/me that the session is over.
    const router = inject(Router);
    effect(() => {
      if (!this.auth.user()) void router.navigate(['/entrar']);
    });

    // Confirming in the e-mail usually happens in another tab: re-check when the user comes back to this one.
    const onVisible = () => {
      if (document.visibilityState === 'visible' && this.auth.user()?.emailConfirmed === false) void this.auth.refresh();
    };
    document.addEventListener('visibilitychange', onVisible);
    inject(DestroyRef).onDestroy(() => {
      document.removeEventListener('visibilitychange', onVisible);
      void this.market.stop();
    });
  }

  protected async resendEmail(): Promise<void> {
    this.resend.set('sending');
    try {
      await this.auth.resendConfirmation();
      this.resend.set('sent');
    } catch (err) {
      this.resendError.set(errorMessage(err, 'Não foi possível reenviar agora.'));
      this.resend.set('error');
    }
  }

  protected logout(): void {
    void this.market.stop();
    void this.auth.logout();
  }
}
