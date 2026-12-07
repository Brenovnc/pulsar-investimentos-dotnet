import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AlertsService } from './alerts.service';
import { MarketService } from './market.service';
import { Alert } from './models';

const alert = (id: string, readAt: string | null = null): Alert => ({
  id, kind: 'price', subscriptionId: 's1', asset: 'PETR4', price: 41, quoteId: 'q-' + id,
  timestamp: '2026-12-07T13:00:00Z', source: 'simulated', receivedAt: '2026-12-07T13:00:01Z', readAt,
  details: { rule: 'gte', targetPrice: 40, previousPrice: 39 },
});

// The badge counts every unread alert of the user (from the API), not only the 8 listed, and follows events.
describe('AlertsService unread count', () => {
  let service: AlertsService;
  let market: MarketService;
  let backend: HttpTestingController;

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(AlertsService);
    market = TestBed.inject(MarketService);
    backend = TestBed.inject(HttpTestingController);

    market.ready$.next();
    backend.expectOne((r) => r.url === '/api/alerts').flush({ items: [alert('a1'), alert('a2', '2026-12-07T13:05:00Z')], page: 1, pageSize: 8, total: 30 });
    backend.expectOne('/api/alerts/unread-count').flush({ count: 17 });
    await new Promise((resolve) => setTimeout(resolve));
  });

  it('starts from the total of the API', () => {
    expect(service.unread()).toBe(17);
  });

  it('goes up when a new alert arrives, once per alert', () => {
    market.alerts$.next(alert('a3'));
    market.alerts$.next(alert('a3'));
    expect(service.unread()).toBe(18);
  });

  it('goes down when an unread alert is marked as read, and not for one already read', async () => {
    const marking = service.markRead(alert('a1'));
    backend.expectOne('/api/alerts/a1/read').flush(null, { status: 204, statusText: 'No Content' });
    await marking;
    expect(service.unread()).toBe(16);

    // The history page may still hold an unread copy of a1: the listed copy is already read.
    const again = service.markRead(alert('a1'));
    backend.expectOne('/api/alerts/a1/read').flush(null, { status: 204, statusText: 'No Content' });
    await again;
    expect(service.unread()).toBe(16);

    // An unread alert that is not among the listed ones (marked on the history page).
    const older = service.markRead(alert('old'));
    backend.expectOne('/api/alerts/old/read').flush(null, { status: 204, statusText: 'No Content' });
    await older;
    expect(service.unread()).toBe(15);
  });
});
