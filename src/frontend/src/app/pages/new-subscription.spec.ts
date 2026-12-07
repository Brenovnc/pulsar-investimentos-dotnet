import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { NewSubscription } from './new-subscription';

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
});
