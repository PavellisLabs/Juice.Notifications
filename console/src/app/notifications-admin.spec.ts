import { KEY_PATTERN } from '../../projects/juice-js/notifications-admin/src/lib/shared/forms';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import {
  Access, AccessService, NOTIFICATIONS_ADMIN_ADMIN_ROLES, NOTIFICATIONS_ADMIN_OPTIONS, NOTIFICATIONS_ADMIN_PAGES, NOTIFICATIONS_ADMIN_ROLES,
  NOTIFICATIONS_ADMIN_SIGNED_IN, NotificationsAdminMenuGuard, notificationsAdminMenus, pageGuard, readAccess, tenantRights,
} from '@juice-js/notifications-admin';
import { Observable, firstValueFrom, isObservable, of } from 'rxjs';

/**
 * juice-layout 2.5's `MenuItem.activePaths`: a `go/…` link redirects to `tenants/{id}/…`, so it never matches the page it leads to; each entry names
 * that page. The layout's matcher is not exported, so this restates its rule (absolute path, `*` one segment, the pages under it count).
 */
describe('the menu marks the page a go/ link lands on', () => {
  // A faithful copy of juice-layout's patternMatch (fesm2022/juice-js-layout.mjs, not exported): the length of the part of the url matched, or -1.
  const score = (url: string, pattern: string) => {
    const want = pattern.split('/').filter(s => !!s);
    const have = url.split('/').filter(s => !!s);
    if (want.length === 0 || have.length < want.length) return -1;
    return want.every((s, i) => s === '*' || s === have[i]) ? have.slice(0, want.length).join('/').length + 1 : -1;
  };
  const matches = (url: string, pattern: string) => score(url, pattern) >= 0;
  const flat = (base: string) => notificationsAdminMenus(base).flatMap(m => [m, ...(m.children ?? [])]).filter(m => !m.children?.length);

  for (const base of ['/', '/alerts/notifications']) {
    it(`gives every entry its page, and the pages under it (base ${base})`, () => {
      const prefix = base === '/' ? '' : base;
      const entries = flat(base);
      expect(entries.length).toBe(17);
      for (const m of entries) {
        // The service's page, and the embedded host's tenant-less one (which a service host never has).
        expect(m.activePaths?.length, m.id).toBe(2);
        const page = m.id === 'overview' ? '' : `/${m.id}`;
        expect(m.activePaths![0]).toBe(`${prefix}/tenants/*${page}`);
        expect(matches(`${prefix}/tenants/t1${page}`, m.activePaths![0]), m.id).toBe(true);
      }
      const byId = (id: string) => entries.find(m => m.id === id)!.activePaths![0];
      expect(matches(`${prefix}/tenants/t1/deliveries/abc`, byId('deliveries'))).toBe(true);
      expect(matches(`${prefix}/tenants/t1/routes`, byId('deliveries'))).toBe(false);
      expect(matches(`${prefix}/tenants/t1/routes`, byId('routes'))).toBe(true);
      // The overview's tenants/* also matches every page under it; the layout takes the longest match, so a detail page is its list's.
      const url = `${prefix}/tenants/t1/deliveries/abc`;
      const best = entries.map(m => ({ id: m.id, s: score(url, m.activePaths![0]) })).sort((a, b) => b.s - a.s)[0];
      expect(score(url, byId('overview'))).toBeGreaterThan(0);
      expect(best.id).toBe('deliveries');
    });
  }
});

/** The library's mode-following parts (phase 5, M44-4): the menu per mode, the page guard, and an older access answer read as the service. */
describe('notifications admin, per hosting mode', () => {
  const embedded: Access = readAccess({ platformAdmin: false, allTenants: false, tenants: [], mode: 'embedded', pages: NOTIFICATIONS_ADMIN_PAGES.embedded });

  it('keeps every item without pages, and drops the people and display groups with the embedded pages, keeping the order', () => {
    const ids = (menus: ReturnType<typeof notificationsAdminMenus>) => menus.map(m => m.children?.length ? [m.id, m.children.map(c => c.id)] : m.id);
    const all = notificationsAdminMenus('/notifications', 1);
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

  // M59 #3: Delivery, Content and People stay top-level groups; every entry (group and child) carries a class guard answering from the roles
  // the host holds, read at each call.
  it('guards every menu entry, groups and children, with the class guard, which follows the current roles at each call', () => {
    const menus = notificationsAdminMenus('/');
    expect(menus.map(m => m.id)).toEqual(expect.arrayContaining(['notifications-admin-delivery', 'notifications-admin-content', 'notifications-admin-people']));
    const kids = (m: (typeof menus)[number]): (typeof menus) => [m, ...(m.children ?? []).flatMap(kids)];
    const children = menus.flatMap(kids);
    expect(children.length).toBeGreaterThan(10);
    expect(children.every(m => (m.canDisplay as unknown[]).length === 1 && (m.canDisplay as unknown[])[0] === NotificationsAdminMenuGuard)).toBe(true);
    const answer = (roles: (() => readonly string[] | null) | null, adminRoles?: readonly string[]) => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [
        ...(roles ? [{ provide: NOTIFICATIONS_ADMIN_ROLES, useValue: roles }] : []),
        ...(adminRoles ? [{ provide: NOTIFICATIONS_ADMIN_ADMIN_ROLES, useValue: adminRoles }] : []),
      ] });
      return TestBed.inject(NotificationsAdminMenuGuard).canDisplay();
    };
    // The same guard instance answers for whoever is signed in now: not a value kept from when it was made (sign-out, then another user).
    let current: string[] = ['notifications-tenant-admin'];
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [{ provide: NOTIFICATIONS_ADMIN_ROLES, useValue: () => current }] });
    const guard = TestBed.inject(NotificationsAdminMenuGuard);
    expect(guard.canDisplay()).toBe(true);
    current = [];
    expect(guard.canDisplay()).toBe(false);
    expect(answer(() => ['viewer'])).toBe(false);
    expect(answer(() => [])).toBe(false);
    expect(answer(() => ['viewer', 'notifications-tenant-admin'])).toBe(true);
    expect(answer(() => ['notifications-platform-admin'])).toBe(true);
    expect(answer(() => ['org-admin'], ['org-admin'])).toBe(true);
    // Unknown (no token yet, or no roles given by the host): shown, the pages still refuse.
    expect(answer(() => null)).toBe(true);
    expect(answer(null)).toBe(true);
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

    // M57 #40 (0.2.0-alpha.73): juice-core's filterMenu treats a function in `canDisplay` as a class (Angular's Type is Function) and
    // injector.get()s it: NG0201 on every page of the host. Only arrays of guard classes (or none) are safe; this menu has none.
    it('builds a menu with no function-valued canDisplay entries (NG0201 on juice-core), narrowed statically by the pages', () => {
      type Item = ReturnType<typeof notificationsAdminMenus>[number];
      const all = (menus: readonly Item[]): Item[] => menus.flatMap(m => [m, ...all(m.children ?? [])]);
      for (const menus of [notificationsAdminMenus('/'), notificationsAdminMenus('/', 1, withoutEscalation)]) {
        for (const m of all(menus)) {
          for (const c of (m.canDisplay ?? []) as unknown[]) expect(/^class\b/.test(Function.prototype.toString.call(c))).toBe(true);
        }
      }
      const ids = all(notificationsAdminMenus('/', 1, withoutEscalation)).map(m => m.id);
      expect(ids).not.toContain('escalation-policies');
      expect(ids).toContain('allowlist');
      expect(ids).not.toContain('subscribers');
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
