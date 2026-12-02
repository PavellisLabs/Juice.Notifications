import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { Observable, firstValueFrom, isObservable, of } from 'rxjs';
import { AccessService, NOTIFICATIONS_ADMIN_OPTIONS, NOTIFICATIONS_ADMIN_SIGNED_IN, pageGuard } from '@juice-js/notifications-admin';
import { homeGuard } from '../../projects/juice-js/notifications-admin/src/lib/core/guards';
import { NoAccessPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/no-access.page';

const URL = '/api/v1/access';

function setup() {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications' } },
      { provide: NOTIFICATIONS_ADMIN_SIGNED_IN, useValue: of('u1') },
    ],
  });
  return { access: TestBed.inject(AccessService), http: TestBed.inject(HttpTestingController), router: TestBed.inject(Router) };
}

type Answer = (r: TestRequest) => void;
const status = (code: number): Answer => r => r.flush(null, { status: code, statusText: 'x' });
const network: Answer = r => r.error(new ProgressEvent('error'), { status: 0 });
const html: Answer = r => r.flush('<html>gateway</html>', { status: 200, statusText: 'OK' });
const empty: Answer = r => r.flush(null);
const granted: Answer = r => r.flush({ tenants: [{ id: 't1', name: 'T' }] });

async function run<T>(guard: () => unknown, answer: Answer, http: HttpTestingController): Promise<T> {
  const result = TestBed.runInInjectionContext(guard as () => unknown);
  const value = isObservable(result) ? firstValueFrom(result as Observable<T>) : Promise.resolve(result as T);
  await Promise.resolve();
  answer(http.expectOne(URL));
  return value;
}

const state = { url: '/notifications/tenants/t1/routes' } as RouterStateSnapshot;
const routeOf = { data: { page: 'routes' } } as unknown as ActivatedRouteSnapshot;

// UX-2 r2-notif-error-noaccess: only a 403 is "no access"; a failed read (network, 5xx, 404, 401, a body that isn't the answer) is "couldn't load".
describe('the access read failing, through the guards', () => {
  for (const [name, answer] of [['500', status(500)], ['503', status(503)], ['404', status(404)], ['401 (expired sign-in)', status(401)],
    ['network error', network], ['an HTML 200', html]] as const) {
    it(`sends a ${name} to no-access with the unavailable reason`, async () => {
      const { http, router } = setup();
      const tree = await run<UrlTree>(() => pageGuard(routeOf, state), answer, http);
      expect(router.serializeUrl(tree)).toContain('reason=unavailable');
    });
  }

  it('sends a 403 and an empty 200 to no-access as no access (reason none), never as unavailable', async () => {
    for (const answer of [status(403), empty]) {
      const { http, router } = setup();
      const tree = await run<UrlTree>(() => homeGuard({} as ActivatedRouteSnapshot, state), answer, http);
      expect(router.serializeUrl(tree)).toContain('reason=none');
    }
  });
});

describe('the no-access page', () => {
  async function render(reason: string | undefined, answer: Answer) {
    const { http, router } = setup();
    const f = TestBed.createComponent(NoAccessPage);
    if (reason) f.componentRef.setInput('reason', reason);
    f.componentRef.setInput('returnUrl', '/notifications/tenants/t1/routes');
    f.detectChanges();
    answer(http.expectOne(URL));
    await f.whenStable();
    f.detectChanges();
    return { f, el: f.nativeElement as HTMLElement, http, router };
  }
  const retry = (el: HTMLElement) => el.querySelector<HTMLButtonElement>('[data-testid="no-access-retry"]')!;

  it('says "Couldn\'t load" with Retry when the read fails, even for a bookmarked reason=none link', async () => {
    for (const reason of ['none', 'unavailable', undefined]) {
      const { el } = await render(reason, status(500));
      expect(el.querySelector('h1')?.textContent).toContain("Couldn't load");
      expect(el.querySelector('[data-testid="no-access"]')).toBeNull();
      expect(retry(el).textContent?.trim()).toBe('Retry');
    }
  });

  it('says "No access here" when the API refuses (403) or grants nothing', async () => {
    for (const answer of [status(403), empty]) {
      const { el } = await render('none', answer);
      expect(el.querySelector('h1')?.textContent).toContain('No access here');
      expect(el.querySelector('[data-testid="no-access"]')).not.toBeNull();
      expect(retry(el).textContent?.trim()).toBe('Try again');
    }
  });

  it('Retry re-reads: a failure stays on the page with a note; a success goes back to the link', async () => {
    const { f, el, http, router } = await render('unavailable', status(500));
    const go = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    document.body.appendChild(el);
    retry(el).focus();
    retry(el).click();
    retry(el).click();
    f.detectChanges();
    expect(retry(el).getAttribute("aria-busy")).toBe("true");
    expect(retry(el).getAttribute("aria-disabled")).toBe("true");
    expect(document.activeElement).toBe(retry(el));
    status(500)(http.expectOne(URL));
    await f.whenStable();
    f.detectChanges();
    expect(go).not.toHaveBeenCalled();
    expect(el.querySelector('[data-testid="no-access-still"]')).not.toBeNull();
    expect(retry(el).disabled).toBe(false);

    retry(el).click();
    granted(http.expectOne(URL));
    await f.whenStable();
    expect(go).toHaveBeenCalledWith('/notifications/tenants/t1/routes');
  });
});
