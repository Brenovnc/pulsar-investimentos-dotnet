import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ConfigService } from '../core/config.service';
import { PriceSubscription } from '../core/models';
import { SubscriptionsService } from '../core/subscriptions.service';
import { NewSubscription } from './new-subscription';

const sub = (id: string): PriceSubscription => ({
  id, asset: 'PETR4', rule: 'gte', targetPrice: 40, functionName: 'price-' + id, createdAt: '2026-12-07T10:00:00Z',
});

// Drives the real template, so the signal-form bindings (text, number, radio) are checked in the DOM.
describe('NewSubscription', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [NewSubscription],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  function type(el: HTMLInputElement, value: string) {
    el.value = value;
    el.dispatchEvent(new Event('input'));
  }

  it('shows the validation messages and sends nothing while invalid', async () => {
    const fixture = TestBed.createComponent(NewSubscription);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;

    type(root.querySelector<HTMLInputElement>('#p-asset')!, 'PETRO');
    root.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    await fixture.whenStable();

    expect(root.querySelector('#p-asset-error')?.textContent).toContain('Use um código da B3');
    expect(root.querySelector('#p-target-error')?.textContent).toContain('Informe o preço-alvo');
    TestBed.inject(HttpTestingController).expectNone('/api/subscriptions/price');
  });

  it('posts the normalized ticker, the chosen rule and the target', async () => {
    const fixture = TestBed.createComponent(NewSubscription);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;

    type(root.querySelector<HTMLInputElement>('#p-asset')!, 'petr4.sa');
    type(root.querySelector<HTMLInputElement>('#p-target')!, '40.5');
    const lte = [...root.querySelectorAll<HTMLInputElement>('input[type=radio]')].find((r) => r.value === 'lte')!;
    lte.click();
    root.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    await fixture.whenStable();

    const req = TestBed.inject(HttpTestingController).expectOne('/api/subscriptions/price');
    expect(req.request.body).toEqual({ asset: 'PETR4', rule: 'lte', targetPrice: 40.5 });
  });

  it('opens the pattern form from ?tipo=padrao and sends only the parameters of the pattern', async () => {
    const fixture = TestBed.createComponent(NewSubscription);
    fixture.componentRef.setInput('tipo', 'padrao');
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;

    type(root.querySelector<HTMLInputElement>('#c-asset')!, 'VALE3');
    const percent = [...root.querySelectorAll<HTMLInputElement>('input[type=radio]')].find((r) => r.value === 'percent_drop')!;
    percent.click();
    await fixture.whenStable();
    type(root.querySelector<HTMLInputElement>('#c-pct')!, '1.5');
    root.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    await fixture.whenStable();

    const req = TestBed.inject(HttpTestingController).expectOne('/api/subscriptions/pattern');
    expect(req.request.body).toEqual({ asset: 'VALE3', pattern: 'percent_drop', pct: 1.5, windowSecs: 300 });
  });

  it('shows how much of the limit is used and blocks the form when it is full', async () => {
    TestBed.inject(ConfigService).limits.set({ priceSubscriptions: 2, patternSubscriptions: 20 });
    TestBed.inject(SubscriptionsService).price.set([sub('a')]);
    const fixture = TestBed.createComponent(NewSubscription);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;

    expect(root.textContent).toContain('Você usa 1 de 2 alvos de preço.');
    expect(root.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBe(false);

    TestBed.inject(SubscriptionsService).price.set([sub('a'), sub('b')]);
    await fixture.whenStable();
    expect(root.textContent).toContain('Você usa 2 de 2 alvos de preço.');
    expect(root.textContent).toContain('Limite atingido');
    expect(root.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBe(true);
  });

  it('shows the message of the API when the server refuses with 409', async () => {
    const fixture = TestBed.createComponent(NewSubscription);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    type(root.querySelector<HTMLInputElement>('#p-asset')!, 'PETR4');
    type(root.querySelector<HTMLInputElement>('#p-target')!, '40');
    root.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    await fixture.whenStable();

    const backend = TestBed.inject(HttpTestingController);
    backend.expectOne('/api/subscriptions/price').flush(
      { title: 'Price target limit reached: 10 of 10. Delete one to create another.', kind: 'price', used: 10, limit: 10 },
      { status: 409, statusText: 'Conflict' });
    await new Promise((resolve) => setTimeout(resolve));
    // The lists on screen were stale: they are reloaded before the error is shown.
    backend.expectOne('/api/subscriptions/price').flush([]);
    backend.expectOne('/api/subscriptions/pattern').flush([]);
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();

    expect(root.querySelector('[role=alert]')?.textContent).toContain('Limite atingido: você já usa 10 de 10 alvos de preço');
  });
});
