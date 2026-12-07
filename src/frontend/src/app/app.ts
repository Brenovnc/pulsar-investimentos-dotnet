import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { Toasts } from './layout/toasts';

@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, Toasts],
  template: `<router-outlet /><app-toasts />`,
})
export class App {
  constructor() {
    // The link of the confirmation e-mail lands on /?emailConfirmed=ok|invalid: keep the result, clean the address.
    const result = new URLSearchParams(location.search).get('emailConfirmed');
    if (result === 'ok' || result === 'invalid') {
      inject(AuthService).confirmation.set(result);
      history.replaceState(null, '', location.pathname);
    }
  }
}
