import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Me } from './models';

/** Result of the link in the confirmation e-mail, which comes back as /?emailConfirmed=ok|invalid. */
export type ConfirmationResult = 'ok' | 'invalid' | null;

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private started?: Promise<void>;
  private refreshing?: Promise<void>;

  readonly user = signal<Me | null>(null);
  /** False when the first check could not reach the API at all (as opposed to "not signed in"). */
  readonly apiReachable = signal(true);
  readonly confirmation = signal<ConfirmationResult>(null);

  /** Gets the CSRF cookie and the current session, once. Guards await it. */
  init(): Promise<void> {
    this.started ??= this.load();
    return this.started;
  }

  private async load(): Promise<void> {
    try {
      // The CSRF cookie must exist before the first POST (login, register).
      await firstValueFrom(this.http.get('/api/auth/csrf'));
      this.apiReachable.set(true);
      this.user.set(await firstValueFrom(this.http.get<Me>('/api/auth/me')));
    } catch (err) {
      if (!(err instanceof HttpErrorResponse && err.status === 401)) this.apiReachable.set(false);
      this.user.set(null);
    }
  }

  async login(email: string, password: string): Promise<void> {
    await this.ensureCsrf();
    this.user.set(await firstValueFrom(this.http.post<Me>('/api/auth/login', { email, password })));
  }

  async register(email: string, password: string): Promise<void> {
    await this.ensureCsrf();
    this.user.set(await firstValueFrom(this.http.post<Me>('/api/auth/register', { email, password })));
  }

  /**
   * Reloads the user: after the e-mail was confirmed in another tab, or when some call answered 401. Only a 401 from
   * /api/auth/me itself signs the user out; an API that is down or restarting changes nothing. Never throws.
   */
  refresh(): Promise<void> {
    this.refreshing ??= firstValueFrom(this.http.get<Me>('/api/auth/me'))
      .then((me) => this.user.set(me))
      .catch((err: unknown) => {
        if (err instanceof HttpErrorResponse && err.status === 401) this.user.set(null);
      })
      .finally(() => (this.refreshing = undefined));
    return this.refreshing;
  }

  resendConfirmation(): Promise<unknown> {
    return firstValueFrom(this.http.post('/api/auth/resend-confirmation', null));
  }

  /** Signs out and reloads the app, which drops every bit of the user's state in memory. */
  async logout(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/auth/logout', null));
    } finally {
      location.assign('/entrar');
    }
  }

  // If the API was down when the app opened, the cookie may still be missing.
  private async ensureCsrf(): Promise<void> {
    if (!document.cookie.includes('XSRF-TOKEN=')) await firstValueFrom(this.http.get('/api/auth/csrf'));
    this.apiReachable.set(true);
  }
}
