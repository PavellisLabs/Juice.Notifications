import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { firstValueFrom, of } from 'rxjs';
import { AccessService, NOTIFICATIONS_ADMIN_OPTIONS, NOTIFICATIONS_ADMIN_SIGNED_IN } from '@juice-js/notifications-admin';
import { NoAccessPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/no-access.page';

function setup() {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications' } },
      { provide: NOTIFICATIONS_ADMIN_SIGNED_IN, useValue: of('u1') },
    ],
  });
  return { access: TestBed.inject(AccessService), http: TestBed.inject(HttpTestingController) };
}

async function fail(status: number, statusText: string) {
  const { access, http } = setup();
  const answer = firstValueFrom(access.load());
  http.expectOne('/api/v1/access').flush(null, { status, statusText });
  return answer;
}

// UX-2 r2-notif-error-noaccess: only a refusal is "no access"; a failed read is "couldn't load".
describe('the access read failing', () => {
  it('reads a 500 or a network error as unavailable, not as a refusal', async () => {
    expect((await fail(500, 'Server Error')).unavailable).toBe(true);
    expect((await fail(503, 'Unavailable')).unavailable).toBe(true);
    expect((await fail(0, '')).unavailable).toBe(true);
  });

  it('reads a 401 or 403 as an empty grant, not as unavailable', async () => {
    for (const status of [401, 403]) {
      const a = await fail(status, 'Refused');
      expect(a.unavailable).toBeUndefined();
      expect(a.tenants).toEqual([]);
      expect(a.allTenants).toBe(false);
    }
  });

  async function render(reason: string): Promise<HTMLElement> {
    const { http } = setup();
    const f = TestBed.createComponent(NoAccessPage);
    f.componentRef.setInput('reason', reason);
    f.detectChanges();
    http.match('/api/v1/access').forEach(r => r.flush({ tenants: [] }));
    await f.whenStable();
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  it('titles a failed read "Couldn\'t load" with a Retry, and a refusal "No access here"', async () => {
    const failed = await render('unavailable');
    expect(failed.querySelector('h1')?.textContent).toContain("Couldn't load");
    expect(failed.querySelector('h1')?.textContent).not.toContain('No access');
    expect(failed.querySelector('[data-testid="no-access-retry"]')?.textContent?.trim()).toBe('Retry');

    const refused = await render('none');
    expect(refused.querySelector('h1')?.textContent).toContain('No access here');
    expect(refused.querySelector('[data-testid="no-access-retry"]')?.textContent?.trim()).toBe('Try again');
  });
});
