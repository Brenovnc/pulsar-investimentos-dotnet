import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { errorMessage } from './api-errors';
import { ConfigService } from './config.service';
import { simulationGuard } from './session';
import { SubscriptionsService } from './subscriptions.service';

describe('ConfigService and the simulation guard', () => {
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    backend = TestBed.inject(HttpTestingController);
  });

  async function runGuard() {
    const result = TestBed.runInInjectionContext(() => simulationGuard({} as never, {} as never));
    await new Promise((resolve) => setTimeout(resolve));
    return result;
  }

  it('lets the simulation page open only when the API says it is on', async () => {
    const guard = runGuard();
    await new Promise((resolve) => setTimeout(resolve));
    backend.expectOne('/api/config').flush({ quoteSimulationEnabled: true, limits: { priceSubscriptions: 10, patternSubscriptions: 20 } });
    expect(await guard).toBe(true);
    expect(TestBed.inject(ConfigService).quoteSimulation()).toBe(true);
  });

  it('sends the user to the dashboard when it is off', async () => {
    const guard = runGuard();
    await new Promise((resolve) => setTimeout(resolve));
    backend.expectOne('/api/config').flush({ quoteSimulationEnabled: false, limits: { priceSubscriptions: 10, patternSubscriptions: 20 } });
    const result = await guard;
    expect(result).toBeInstanceOf(UrlTree);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/');
  });

  it('keeps simulation hidden and asks again later when the API did not answer', async () => {
    const config = TestBed.inject(ConfigService);
    const first = config.init();
    backend.expectOne('/api/config').flush(null, { status: 502, statusText: 'Bad Gateway' });
    await first;
    expect(config.quoteSimulation()).toBe(false);
    expect(config.limits()).toBeNull();

    const second = config.init();
    backend.expectOne('/api/config').flush({ quoteSimulationEnabled: true, limits: { priceSubscriptions: 1, patternSubscriptions: 2 } });
    await second;
    expect(config.limits()).toEqual({ priceSubscriptions: 1, patternSubscriptions: 2 });
  });
});

describe('subscription limits', () => {
  it('computes the usage from the lists and the configured limits', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const subs = TestBed.inject(SubscriptionsService);
    expect(subs.priceUsage()).toBeNull(); // limits unknown

    TestBed.inject(ConfigService).limits.set({ priceSubscriptions: 2, patternSubscriptions: 20 });
    subs.price.set([{ id: 'a' }, { id: 'b' }] as never);
    expect(subs.priceUsage()).toEqual({ used: 2, limit: 2, full: true });
    expect(subs.patternUsage()).toEqual({ used: 0, limit: 20, full: false });
  });

  it('translates the 409 of the API with the numbers', () => {
    const conflict = (title: string) => new HttpErrorResponse({ status: 409, error: { title } });
    expect(errorMessage(conflict('Price target limit reached: 10 of 10. Delete one to create another.')))
      .toBe('Limite atingido: você já usa 10 de 10 alvos de preço. Exclua um para criar outro.');
    expect(errorMessage(conflict('Pattern limit reached: 20 of 20. Delete one to create another.')))
      .toBe('Limite atingido: você já usa 20 de 20 padrões. Exclua um para criar outro.');
  });
});
