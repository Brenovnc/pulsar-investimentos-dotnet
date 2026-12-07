import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Settings } from './settings';

// The save button explains itself: "Nenhuma alteração" when disabled, "Salvo" after saving.
describe('Settings', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Settings],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  it('says why saving is disabled, then confirms the save', async () => {
    const fixture = TestBed.createComponent(Settings);
    const backend = TestBed.inject(HttpTestingController);
    backend.expectOne('/api/preferences/email').flush({ enabled: true, frequency: 'immediate' });
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    const button = root.querySelector<HTMLButtonElement>('button[type=submit]')!;
    const state = () => root.querySelector('#save-state')!.textContent!.trim();

    expect(button.disabled).toBe(true);
    expect(state()).toBe('Nenhuma alteração');

    const hourly = root.querySelector<HTMLInputElement>('input[type=radio][value=hourly]')!;
    hourly.click();
    await fixture.whenStable();
    expect(button.disabled).toBe(false);
    expect(state()).toBe('Alterações não salvas');

    // Back to the saved value: nothing to save again.
    root.querySelector<HTMLInputElement>('input[type=radio][value=immediate]')!.click();
    await fixture.whenStable();
    expect(state()).toBe('Nenhuma alteração');

    hourly.click();
    await fixture.whenStable();
    button.click();
    const put = backend.expectOne((r) => r.method === 'PUT' && r.url === '/api/preferences/email');
    expect(put.request.body).toEqual({ enabled: true, frequency: 'hourly' });
    put.flush({ enabled: true, frequency: 'hourly' });
    await fixture.whenStable();

    expect(state()).toBe('Salvo');
    expect(button.disabled).toBe(true);
  });
});
