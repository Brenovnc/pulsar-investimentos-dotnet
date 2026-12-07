import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';
import { sessionInterceptor } from './session';

// The user stays on the page while the API is down; only a 401 confirmed by /api/auth/me signs them out.
describe('sessionInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let auth: AuthService;
  const me = { id: 'u1', email: 'ana@exemplo.com', emailConfirmed: true };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([sessionInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.user.set(me);
  });

  const settle = () => new Promise((resolve) => setTimeout(resolve));

  async function callAnswering(status: number) {
    const call = firstValueFrom(http.get('/api/alerts')).catch(() => undefined);
    backend.expectOne('/api/alerts').flush(null, { status, statusText: 'x' });
    await call;
  }

  it('keeps the user when the API is unreachable', async () => {
    await callAnswering(502);
    await callAnswering(504);
    backend.expectNone('/api/auth/me');
    expect(auth.user()).toEqual(me);
  });

  it('keeps the user when a 401 cannot be confirmed because the API went down', async () => {
    await callAnswering(401);
    backend.expectOne('/api/auth/me').flush(null, { status: 502, statusText: 'Bad Gateway' });
    await settle();
    expect(auth.user()).toEqual(me);
  });

  it('signs out when /api/auth/me also answers 401, asking only once for several failed calls', async () => {
    await callAnswering(401);
    await callAnswering(401);
    backend.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    expect(auth.user()).toBeNull();
  });
});
