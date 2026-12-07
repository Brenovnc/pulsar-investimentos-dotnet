import { Component } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { routes } from '../app.routes';
import { authGuard, simulationGuard } from './session';

@Component({ template: '' })
class Blank {}

const me = { id: 'u1', email: 'ana@exemplo.com', emailConfirmed: true };
const config = (quoteSimulationEnabled: boolean) => ({
  quoteSimulationEnabled,
  limits: { priceSubscriptions: 10, patternSubscriptions: 20 },
});

// Runs the guards inside the real router, as the app does at start-up: a guard that calls inject() after an await
// fails with NG0203 only there (calling the function directly in an injection context hides it).
describe('route guards in the router', () => {
  let backend: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          {
            path: '',
            canActivate: [authGuard],
            component: Blank,
            children: [
              { path: '', component: Blank },
              { path: 'simular', canActivate: [simulationGuard], component: Blank },
            ],
          },
          { path: 'entrar', component: Blank },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  const tick = () => new Promise((resolve) => setTimeout(resolve));

  /** Navigates, answering what the guards ask: the session and /api/config. */
  async function open(url: string, answers: { me: object | null; config?: object }) {
    const navigation = router.navigateByUrl(url);
    await tick();
    backend.expectOne('/api/auth/csrf').flush({});
    await tick();
    const session = backend.expectOne('/api/auth/me');
    if (answers.me) session.flush(answers.me);
    else session.flush(null, { status: 401, statusText: 'Unauthorized' });
    await tick();
    if (answers.config) {
      backend.expectOne('/api/config').flush(answers.config);
      await tick();
    }
    await navigation;
    return router.url;
  }

  it('starts the app on the dashboard: session first, then the configuration', async () => {
    expect(await open('/', { me, config: config(true) })).toBe('/');
  });

  it('sends a signed-out visitor to the sign-in page without asking for the configuration', async () => {
    expect(await open('/', { me: null })).toBe('/entrar');
    backend.expectNone('/api/config');
  });

  it('opens /simular when the simulation is on', async () => {
    expect(await open('/simular', { me, config: config(true) })).toBe('/simular');
  });

  it('sends /simular back to the dashboard when the simulation is off', async () => {
    expect(await open('/simular', { me, config: config(false) })).toBe('/');
  });

  it('keeps /simular closed while the API does not answer /api/config', async () => {
    const navigation = router.navigateByUrl('/simular');
    await tick();
    backend.expectOne('/api/auth/csrf').flush({});
    await tick();
    backend.expectOne('/api/auth/me').flush(me);
    await tick();
    // Each guard asks again (a failure is not remembered) and fails the same way: hidden by default. The redirect to
    // the dashboard runs the signed-in guard once more.
    for (let attempt = 0; attempt < 3; attempt++) {
      backend.expectOne('/api/config').flush(null, { status: 502, statusText: 'Bad Gateway' });
      await tick();
    }
    await navigation;
    expect(router.url).toBe('/');
  });
});

describe('app routes', () => {
  it('protect /simular with the simulation guard, inside the signed-in area', () => {
    const area = routes.find((r) => r.path === '' && r.canActivate?.includes(authGuard));
    const simular = area?.children?.find((r) => r.path === 'simular');
    expect(simular?.canActivate).toEqual([simulationGuard]);
  });
});
