import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { AuthService } from '../core/auth.service';
import { MarketService } from '../core/market.service';
import { Shell } from './shell';

// The account menu of narrow screens: a button and a dropdown right below it, closed by Esc, a click outside or Tab.
describe('Shell account menu', () => {
  beforeEach(() => {
    // No real SignalR connection in tests.
    const market = {
      state: signal('connected'), failing: signal([]), quotes: signal({}), statuses: signal({}), recent: signal({}),
      ready$: new Subject<void>(), alerts$: new Subject(), start: async () => undefined, stop: async () => undefined,
      loadSnapshot: async () => undefined,
    };
    TestBed.configureTestingModule({
      imports: [Shell],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: MarketService, useValue: market }],
    });
    TestBed.inject(AuthService).user.set({ id: 'u1', email: 'ana@exemplo.com', emailConfirmed: true });
  });

  async function setup() {
    const fixture = TestBed.createComponent(Shell);
    document.body.appendChild(fixture.nativeElement);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    const button = root.querySelector<HTMLButtonElement>('[aria-controls=user-menu]')!;
    const menu = () => root.querySelector('#user-menu');
    const open = async () => {
      button.click();
      await fixture.whenStable();
    };
    return { fixture, root, button, menu, open };
  }

  it('opens below the button and closes with Esc, returning focus to the button', async () => {
    const { fixture, button, menu, open } = await setup();
    expect(menu()).toBeNull();
    expect(button.getAttribute('aria-expanded')).toBe('false');

    await open();
    expect(menu()?.textContent).toContain('ana@exemplo.com');
    expect(menu()?.classList).toContain('absolute');
    expect(button.getAttribute('aria-expanded')).toBe('true');

    menu()!.querySelector('button')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await fixture.whenStable();
    expect(menu()).toBeNull();
    expect(document.activeElement).toBe(button);
  });

  it('closes on a click outside but not on a click inside', async () => {
    const { fixture, menu, open } = await setup();
    await open();

    menu()!.querySelector('p')!.click();
    await fixture.whenStable();
    expect(menu()).not.toBeNull();

    document.body.click();
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });

  it('closes when the keyboard focus leaves it', async () => {
    const { fixture, root, menu, open } = await setup();
    await open();

    const outside = root.querySelector<HTMLElement>('nav a')!;
    menu()!.querySelector('button')!.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: outside }));
    await fixture.whenStable();
    expect(menu()).toBeNull();
  });
});
