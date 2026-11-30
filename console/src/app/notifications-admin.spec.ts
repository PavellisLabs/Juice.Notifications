import { KEY_PATTERN } from '../../projects/juice-js/notifications-admin/src/lib/shared/forms';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import {
  Access, AccessService, NOTIFICATIONS_ADMIN_OPTIONS, NOTIFICATIONS_ADMIN_PAGES, NOTIFICATIONS_ADMIN_SIGNED_IN, notificationsAdminMenus, pageGuard,
  readAccess, resetOfferedPages, tenantRights,
} from '@juice-js/notifications-admin';
import { Observable, firstValueFrom, isObservable, of } from 'rxjs';

/** The library's mode-following parts (phase 5, M44-4): the menu per mode, the page guard, and an older access answer read as the service. */
describe('notifications admin, per hosting mode', () => {
  const embedded: Access = readAccess({ platformAdmin: false, allTenants: false, tenants: [], mode: 'embedded', pages: NOTIFICATIONS_ADMIN_PAGES.embedded });

  it('keeps every item without pages, and drops the people and display groups with the embedded pages, keeping the order', () => {
    const all = notificationsAdminMenus('/notifications', 1);
    const ids = (menus: ReturnType<typeof notificationsAdminMenus>) => menus.map(m => m.children?.length ? [m.id, m.children.map(c => c.id)] : m.id);
    expect(all.map(m => m.id)).toContain('notifications-admin-people');
    expect(all.find(m => m.id === 'notifications-admin-content')?.children?.map(c => c.id)).toEqual(['types', 'display-groups']);

    const menu = notificationsAdminMenus('/notifications', 10, NOTIFICATIONS_ADMIN_PAGES.embedded);
    expect(ids(menu)).toEqual([
      'overview', 'deliveries', 'notifications', 'correlations', 'storms',
      ['notifications-admin-delivery', ['integrations', 'routes', 'mutes', 'escalation-policies', 'allowlist']],
      ['notifications-admin-content', ['types']],
      'settings',
    ]);
    // Orders follow on, and a group links to its first page left.
    expect(menu.map(m => m.order)).toEqual([10, 11, 12, 13, 14, 15, 16, 17]);
    expect(menu.find(m => m.id === 'notifications-admin-content')?.routerLink).toBe('/notifications/go/types');
  });

  it('reads an answer without a mode, pages or rights as the service with every page and right', () => {
    const old = readAccess({ platformAdmin: true, allTenants: false, tenants: [{ id: 't1', name: null } as never] });
    expect(old.mode).toBe('service');
    expect(old.pages).toEqual(NOTIFICATIONS_ADMIN_PAGES.service);
    expect(old.tenants[0].rights).toEqual(['read', 'operate', 'configure']);
    expect(readAccess(null)).toMatchObject({ mode: 'service', tenants: [] });
  });

  it('sends a page the deployment lacks to no-access with the page reason, and lets the others through', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications' } },
        { provide: AccessService, useValue: { load: () => of(embedded) } },
      ],
    });
    const run = async (page: string | undefined) => {
      const route = { data: page ? { page } : {} } as unknown as ActivatedRouteSnapshot;
      const state = { url: `/notifications/tenants/t1/${page ?? ''}` } as RouterStateSnapshot;
      const result = TestBed.runInInjectionContext(() => pageGuard(route, state));
      return isObservable(result) ? await firstValueFrom(result as Observable<boolean | UrlTree>) : result;
    };

    const refused = await run('subscribers');
    expect(refused).toBeInstanceOf(UrlTree);
    const router = TestBed.inject(Router);
    expect(router.serializeUrl(refused as UrlTree)).toBe('/notifications/no-access?reason=page&returnUrl=%2Fnotifications%2Ftenants%2Ft1%2Fsubscribers');
    expect(await run('routes')).toBe(true);
    expect(await run(undefined)).toBe(true);
  });

  describe('a host that narrowed its pages (M57)', () => {
    const withoutEscalation = NOTIFICATIONS_ADMIN_PAGES.embedded.filter(p => p !== 'escalation-policies');

    it('reads the pages the answer lists, and falls back to the mode\'s built-in list only when it has none', () => {
      const narrowed = readAccess({ mode: 'embedded', pages: withoutEscalation, tenants: [] });
      expect(narrowed.pages).toEqual(withoutEscalation);
      expect(readAccess({ mode: 'embedded', tenants: [] }).pages).toEqual(NOTIFICATIONS_ADMIN_PAGES.embedded);
      expect(readAccess({ mode: 'service', tenants: [] }).pages).toEqual(NOTIFICATIONS_ADMIN_PAGES.service);
    });

    it('sends the left-out page to no-access with the page reason and lets the others through', async () => {
      const narrowed = readAccess({ mode: 'embedded', pages: withoutEscalation, tenants: [] });
      TestBed.configureTestingModule({
        providers: [
          provideRouter([]),
          { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications' } },
          { provide: AccessService, useValue: { load: () => of(narrowed) } },
        ],
      });
      const run = async (page: string) => {
        const route = { data: { page } } as unknown as ActivatedRouteSnapshot;
        const result = TestBed.runInInjectionContext(() => pageGuard(route, { url: `/notifications/tenants/t1/${page}` } as RouterStateSnapshot));
        return isObservable(result) ? await firstValueFrom(result as Observable<boolean | UrlTree>) : result;
      };
      expect(await run('escalation-policies')).toBeInstanceOf(UrlTree);
      expect(await run('routes')).toBe(true);
    });

    it('shows each menu item only while the last access read offers its page, and every item before a read', () => {
      TestBed.configureTestingModule({
        providers: [
          provideHttpClient(), provideHttpClientTesting(),
          { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/' } },
          { provide: NOTIFICATIONS_ADMIN_SIGNED_IN, useValue: of('u1') },
        ],
      });
      resetOfferedPages();
      const shown = () => {
        const visible = (m: ReturnType<typeof notificationsAdminMenus>[number]): boolean => (m.canDisplay as (() => boolean)[]).every(c => c());
        return notificationsAdminMenus('/').filter(visible).flatMap(m => (m.children?.length ? m.children.filter(visible) : [m]).map(c => c.id));
      };
      // Before the first read every item of the menu shows, as the host's `pages` narrowed it statically.
      expect(shown()).toContain('escalation-policies');
      const narrowed = notificationsAdminMenus('/', 1, withoutEscalation);
      const narrowedShown = narrowed.filter(m => (m.canDisplay as (() => boolean)[]).every(c => c()))
        .flatMap(m => (m.children?.length ? m.children : [m]).map(c => c.id));
      expect(narrowedShown).not.toContain('escalation-policies');
      expect(narrowedShown).toContain('allowlist');

      const service = TestBed.inject(AccessService);
      // A read dropped before its answer (try again) sets nothing.
      service.load().subscribe();
      service.refresh();
      const http = TestBed.inject(HttpTestingController);
      http.expectOne('/api/v1/access').flush({ platformAdmin: false, allTenants: false, tenants: [], mode: 'embedded', pages: NOTIFICATIONS_ADMIN_PAGES.embedded });
      expect(shown()).toContain('escalation-policies');

      service.load().subscribe();
      http.expectOne('/api/v1/access').flush({ platformAdmin: false, allTenants: false, tenants: [], mode: 'embedded', pages: withoutEscalation });

      expect(shown()).not.toContain('escalation-policies');
      expect(shown()).toContain('allowlist');
      // A group with none of its pages left goes: the people group is gone for an embedded host.
      expect(shown()).not.toContain('subscribers');
      resetOfferedPages();
    });
  });

  it('reads the rights of the tenant the page shows, every right under allTenants, and none before the access is read', () => {
    const read = (a: Access | undefined, tenant: string) => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [{ provide: AccessService, useValue: { load: () => (a ? of(a) : new Observable<Access>()) } }] });
      return TestBed.runInInjectionContext(() => tenantRights(() => tenant));
    };
    const operator = readAccess({ platformAdmin: false, allTenants: false, mode: 'embedded', pages: NOTIFICATIONS_ADMIN_PAGES.embedded,
      tenants: [{ id: 'T1', name: null, rights: ['read', 'operate'] }] });
    const rights = read(operator, 't1');
    expect([rights.configure(), rights.operate()]).toEqual([false, true]);
    const other = read(operator, 't2');
    expect([other.configure(), other.operate()]).toEqual([false, false]);
    const platform = read(readAccess({ platformAdmin: true, allTenants: true, tenants: [] }), 'any');
    expect([platform.configure(), platform.operate()]).toEqual([true, true]);
    const unread = read(undefined, 't1');
    expect([unread.configure(), unread.operate()]).toEqual([false, false]);
  });

  it('gives inputs key patterns a browser compiles (the v flag: a bare - in a class is a syntax error and the pattern is dropped)', () => {
    expect(() => new RegExp(`^(?:${KEY_PATTERN})$`, 'v')).not.toThrow();
    expect(['a', 'e2e-hooks'].every(k => new RegExp(`^(?:${KEY_PATTERN})$`, 'v').test(k))).toBe(true);
    expect(['E2e', '2x', 'a_b'].some(k => new RegExp(`^(?:${KEY_PATTERN})$`, 'v').test(k))).toBe(false);
  });
});
