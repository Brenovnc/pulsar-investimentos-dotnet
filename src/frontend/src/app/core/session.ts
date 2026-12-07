import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';
import { ConfigService } from './config.service';

/**
 * A 401 on a signed-in call may mean the session is gone: AuthService confirms it with /api/auth/me, and the shell
 * leaves for the sign-in page only then. Errors of an API that is down (0, 502, 504) never sign the user out.
 */
export const sessionInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  return next(req).pipe(
    catchError((err: unknown) => {
      const authCall = req.url.startsWith('/api/auth/');
      if (err instanceof HttpErrorResponse && err.status === 401 && !authCall && auth.user()) void auth.refresh();
      return throwError(() => err);
    }),
  );
};

export const authGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const config = inject(ConfigService); // inject() only works before the first await
  await auth.init();
  if (!auth.user()) return router.createUrlTree(['/entrar']);
  await config.init(); // the shell and the pages already know what to show
  return true;
};

/** The simulation page exists only when the API allows it (ENABLE_QUOTE_SIMULATION). */
export const simulationGuard: CanActivateFn = async () => {
  const config = inject(ConfigService);
  const router = inject(Router);
  await config.init();
  return config.quoteSimulation() ? true : router.createUrlTree(['/']);
};

export const guestGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.init();
  return auth.user() ? router.createUrlTree(['/']) : true;
};
