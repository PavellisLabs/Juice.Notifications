import { HttpClient, HttpErrorResponse, HttpResponse, provideHttpClient, withInterceptors, withInterceptorsFromDi } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type, inject } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { ActivatedRouteSnapshot, Router, provideRouter, withComponentInputBinding, withRouterConfig } from '@angular/router';
import { NEVER, defer, of, throwError } from 'rxjs';
import {
  AccessService, NOTIFICATIONS_ADMIN_OPTIONS, NOTIFICATIONS_ADMIN_PAGES, NOTIFICATIONS_ADMIN_ROUTES, NOTIFICATIONS_ADMIN_SIGNED_IN,
  notificationsAdminMenus, provideNotificationsAdmin, readAccess,
} from '@juice-js/notifications-admin';
import { AllowlistPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/allowlist.page';
import { CorrelationPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/correlation.page';
import { CorrelationsPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/correlations.page';
import { DeliveriesPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/deliveries.page';
import { DeliveryPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/delivery.page';
import { EscalationPoliciesPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/escalation-policies.page';
import { IntegrationPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/integration.page';
import { IntegrationsPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { MutesPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/mutes.page';
import { NoAccessPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/no-access.page';
import { NotificationPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/notification.page';
import { NotificationsPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/notifications.page';
import { OverviewPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/overview.page';
import { RoutesPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { SettingsPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/settings.page';
import { StormsPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/storms.page';
import { TenantShellPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/tenant-shell.page';
import { TypePage } from '../../projects/juice-js/notifications-admin/src/lib/pages/type.page';
import { TypesPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/types.page';
import { NeedsRole, TenantLinkPipe, problemText } from '../../projects/juice-js/notifications-admin/src/lib/shared/ui';
import { NotificationsAdminApi } from '../../projects/juice-js/notifications-admin/src/lib/core/api.service';
import { click, emptyApi, render, root, settle, submitForm } from './forms/harness';

const LOCAL = '0193f0aa-0000-7000-8000-0000000000a1';
const OTHER = '0193f0aa-0000-7000-8000-0000000000b2';
const RIGHTS = ['read', 'operate', 'configure'] as const;
const KEY = 'notifications-admin.tenant';

/** Nothing the local console shows may name a tenant: not the text, not a title, label or placeholder, not the URL, not the id. */
export function expectNoTenant(el: HTMLElement, router: Router): void {
  const seen = [el.textContent ?? '', router.url,
    ...[...el.querySelectorAll('[title],[aria-label],[placeholder],[href]')].flatMap(e => ['title', 'aria-label', 'placeholder', 'href'].map(a => e.getAttribute(a) ?? ''))];
  for (const text of seen) {
    expect(text).not.toMatch(/tenant/i);
    expect(text.toLowerCase()).not.toContain(LOCAL);
  }
}

const embeddedAccess = (tenants: { id: string; name: string | null }[] = [{ id: LOCAL, name: null }]) => readAccess({
  platformAdmin: false, allTenants: false, mode: 'embedded', pages: NOTIFICATIONS_ADMIN_PAGES.embedded,
  tenants: tenants.map(t => ({ ...t, rights: RIGHTS })),
});

const serviceAccess = () => ({ ...embeddedAccess(), mode: 'service', pages: NOTIFICATIONS_ADMIN_PAGES.service });

const options = (embedded: boolean) => ({ provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications', embedded } });

/** The app's routes mounted at /notifications, the access answered by `answer` (a body, or an error), signed in; `embedded` is the host's option. */
function routed(answer: unknown, embedded = true) {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'notifications', children: NOTIFICATIONS_ADMIN_ROUTES }, { path: '**', data: { notFound: true }, children: [] }], withComponentInputBinding(),
        withRouterConfig({ paramsInheritanceStrategy: 'always' })),
      provideHttpClient(withInterceptors([req => answer instanceof HttpErrorResponse ? throwError(() => answer) : of(new HttpResponse({ body: answer, url: req.url }))])),
      options(embedded),
      { provide: NOTIFICATIONS_ADMIN_SIGNED_IN, useValue: of('u1') },
    ],
  });
  return TestBed.inject(Router);
}

/** Whether the navigation ended on the host's not-found route. */
function notFound(router: Router): boolean {
  return router.routerState.snapshot.root.firstChild?.data['notFound'] === true;
}

/** The tenant the page at the end of a navigation was given (its resolved or route data). */
function workingTenant(router: Router): string | undefined {
  let route: ActivatedRouteSnapshot | null = router.routerState.snapshot.root;
  while (route?.firstChild) route = route.firstChild;
  return route?.paramMap.get('tenantId') ?? route?.data['tenantId'];
}

describe('embedded: the URLs have no tenant', () => {
  beforeEach(() => sessionStorage.clear());

  it('embedded_old_tenant_link_redirects', async () => {
    const router = routed(embeddedAccess());
    await router.navigateByUrl(`/notifications/tenants/${LOCAL.toUpperCase()}/deliveries/42/?x=1#f`);
    expect(router.url).toBe('/notifications/deliveries/42?x=1#f');
    expect(workingTenant(router)).toBe(LOCAL);
    await router.navigateByUrl(`/notifications/tenants/${LOCAL.toUpperCase()}/deliveries/`);
    expect(router.url).toBe('/notifications/deliveries');
    await router.navigateByUrl(`/notifications/tenants/${LOCAL}`);
    expect(router.url).toBe('/notifications/overview');
  });

  it('embedded_old_link_naming_another_tenant_goes_to_the_same_page_and_never_names_the_working_tenant', async () => {
    const router = routed(embeddedAccess());
    await router.navigateByUrl(`/notifications/tenants/${OTHER}/deliveries`);
    expect(router.url).toBe('/notifications/deliveries');
    expect(workingTenant(router)).toBe(LOCAL);
  });

  /** A host whose sign-in guard guards the mount (and the rest), and a user for whom signing in has not happened (it never emits). */
  function signedOutHost(embedded: boolean) {
    let signedIn = true;
    const login = () => inject(Router).parseUrl('/login');
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'notifications', canActivate: [login], children: NOTIFICATIONS_ADMIN_ROUTES }, { path: 'login', children: [] },
          { path: '**', canActivate: [login], children: [] }], withComponentInputBinding(), withRouterConfig({ paramsInheritanceStrategy: 'always' })),
        provideHttpClient(withInterceptors([req => of(new HttpResponse({ body: embeddedAccess(), url: req.url }))])),
        options(embedded),
        { provide: NOTIFICATIONS_ADMIN_SIGNED_IN, useValue: defer(() => signedIn ? of('u1') : NEVER) },
      ],
    });
    return { router: TestBed.inject(Router), signOut: () => { signedIn = false; } };
  }

  for (const embedded of [true, false]) {
    it(`signed_out_every_path_reaches_sign_in (${embedded ? 'embedded' : 'service'})`, async () => {
      const { router, signOut } = signedOutHost(embedded);
      signOut();
      for (const url of ['/notifications/deliveries', '/notifications/foo', `/notifications/tenants/${LOCAL}/deliveries`, '/notifications/overview']) {
        await router.navigateByUrl(url);
        expect(router.url, url).toBe('/login');
      }
    });
  }

  // The routes follow the option, whatever the access read does: an embedded host ends on no-access, a service host on its not-found.
  for (const status of [503, 403]) {
    for (const url of ['/notifications/deliveries', `/notifications/tenants/${LOCAL}/deliveries/42/`]) {
      it(`embedded_access_${status}_ends_on_no_access: ${url.includes('tenants') ? 'legacy link' : 'page'}`, async () => {
        const router = routed(new HttpErrorResponse({ status }));
        await router.navigateByUrl(url);
        expect(router.url).toContain(status === 503 ? '/notifications/no-access?reason=unavailable' : '/notifications/no-access?reason=none');
      });
    }

    it(`service_access_${status}_embedded_only_links_reach_not_found`, async () => {
      const router = routed(new HttpErrorResponse({ status }), false);
      for (const url of ['/notifications/deliveries', `/notifications/tenants/${LOCAL}/deliveries/42/`]) {
        await router.navigateByUrl(url);
        expect(notFound(router), url).toBe(true);
      }
    });

    it(`service_access_${status}_tenant_link_ends_on_no_access`, async () => {
      const router = routed(new HttpErrorResponse({ status }), false);
      await router.navigateByUrl(`/notifications/tenants/${LOCAL}/deliveries/42`);
      expect(router.url).toContain(status === 503 ? '/notifications/no-access?reason=unavailable' : '/notifications/no-access?reason=tenant');
    });
  }

  it('embedded_pages_take_the_tenant_from_the_access_answer', async () => {
    const router = routed(embeddedAccess([{ id: LOCAL, name: null }, { id: OTHER, name: null }]));
    await router.navigateByUrl('/notifications/routes');
    expect(workingTenant(router)).toBe(LOCAL);
  });

  it('embedded_go_links_are_tenantless', async () => {
    const router = routed(embeddedAccess());
    await router.navigateByUrl('/notifications/go/deliveries?status=failed');
    expect(router.url).toBe('/notifications/deliveries?status=failed');
    await router.navigateByUrl('/notifications');
    expect(router.url).toBe('/notifications/overview');
  });

  it('embedded_tenant_link_pipe_is_tenantless', () => {
    const router = routed(embeddedAccess());
    const link = TestBed.runInInjectionContext(() => new TenantLinkPipe().transform(['deliveries', 'd1'], LOCAL));
    expect(router.createUrlTree(link).toString()).toBe('/notifications/deliveries/d1');
  });

  it('embedded_ignores_stale_session_tenant', async () => {
    sessionStorage.setItem(KEY, OTHER);
    const read = vi.spyOn(Storage.prototype, 'getItem');
    const write = vi.spyOn(Storage.prototype, 'setItem');
    const router = routed(embeddedAccess());
    await router.navigateByUrl('/notifications/go/routes');
    await router.navigateByUrl(`/notifications/tenants/${LOCAL}/mutes`);
    expect(router.url).toBe('/notifications/mutes');
    expect(workingTenant(router)).toBe(LOCAL);
    expect(read).not.toHaveBeenCalled();
    expect(write).not.toHaveBeenCalled();
    expect(sessionStorage.getItem(KEY)).toBe(OTHER);
    read.mockRestore();
    write.mockRestore();
  });

  it('embedded_no_rights_shows_plain_no_access', async () => {
    const router = routed(embeddedAccess([]));
    await router.navigateByUrl('/notifications/deliveries');
    expect(router.url).toContain('/notifications/no-access?reason=none');
    await router.navigateByUrl('/notifications');
    expect(router.url).toContain('/notifications/no-access?reason=none');
  });

  it('service_with_an_answer_without_mode_keeps_its_tenant_urls', async () => {
    const router = routed({ platformAdmin: false, allTenants: false, tenants: [{ id: LOCAL, name: null }] }, false);
    await router.navigateByUrl('/notifications/go/deliveries');
    expect(router.url).toBe(`/notifications/tenants/${LOCAL}/deliveries`);
    expect(sessionStorage.getItem(KEY)).toBe(LOCAL);
    await router.navigateByUrl('/notifications/deliveries');
    expect(notFound(router)).toBe(true);
  });

  it('service_embedded_only_urls_reach_not_found', async () => {
    const router = routed(serviceAccess(), false);
    for (const url of [`/notifications/tenants/${LOCAL}/foo`, '/notifications/tenants', `/notifications/tenants/${LOCAL}/deliveries/42/`,
      '/notifications/deliveries', '/notifications/overview']) {
      await router.navigateByUrl(url);
      expect(notFound(router), url).toBe(true);
    }
  });

  it('embedded_unknown_urls_stay_not_found', async () => {
    const router = routed(embeddedAccess());
    await router.navigateByUrl('/notifications/nothing-here');
    expect(notFound(router)).toBe(true);
  });

  it('service_mode_urls_keep_their_tenant', async () => {
    const router = routed(serviceAccess(), false);
    await router.navigateByUrl(`/notifications/tenants/${LOCAL}/deliveries/42?x=1`);
    expect(router.url).toBe(`/notifications/tenants/${LOCAL}/deliveries/42?x=1`);
    await router.navigateByUrl('/notifications');
    expect(router.url).toBe(`/notifications/tenants/${LOCAL}`);
  });

  it('embedded_menu_marks_the_tenantless_pages', () => {
    const entries = notificationsAdminMenus('/notifications', 1, NOTIFICATIONS_ADMIN_PAGES.embedded).flatMap(m => [m, ...(m.children ?? [])]);
    expect(entries.find(m => m.id === 'deliveries')!.activePaths).toContain('/notifications/deliveries');
    expect(entries.find(m => m.id === 'overview')!.activePaths).toContain('/notifications/overview');
  });
});

describe('embedded: every page shows no tenant', () => {
  const at = '2026-12-01T00:00:00Z';
  const delivery = { id: 'd1', requestId: 'n1', type: 'a.b', channel: 'email', integration: 'hooks', destinationKey: 'ops', status: 'failed', attempts: 1,
    failureCategory: 'provider', lastError: 'boom', createdAt: at, firstAttemptAt: at, completedAt: at, failovers: 0 };
  const notification = { id: 'n1', type: 'a.b', typeVersion: 1, application: 'app', correlationKey: 'k', priority: 'normal', state: 'planned', error: null,
    actor: null, acceptedAt: at };
  const correlation = { id: 'c1', application: 'app', key: 'k', state: 'open', acknowledgedBy: null, acknowledgedAt: null, resolvedAt: null, outcome: null,
    createdAt: at, lastRequestAt: at };
  const integration = { key: 'hooks', channel: 'webhook', kind: 'webhook', settings: {}, secretRef: null, priority: 1, enabled: true, managedBy: 'api', updatedAt: at,
    targets: [{ key: 'ops', address: 'https://example.test/hook', addressRef: null, enabled: true, managedBy: 'api', updatedAt: at }] };
  const page = (item: unknown) => () => of({ items: [item], next: null });
  const fixtures: Record<string, unknown> = {
    deliveries: page(delivery), notifications: page(notification), correlations: page(correlation),
    mutes: () => of([{ id: 'm1', match: {}, startsAt: at, endsAt: null, reason: null, createdBy: null, createdAt: at, cancelledAt: null, appliesToMandatory: false }]),
    recipients: page({ id: 'r1', kind: 'route', namedAs: 'ops', via: [], subscriberId: null, route: 'r', channel: null, address: null, resolver: 'local',
      outcome: 'muted', bypassed: ['tenant-mute'], escalationStep: 0, digest: null, createdAt: at, name: null,
      deliveries: [{ id: 'd1', channel: 'email', destinationKey: 'ops', status: 'failed', failureCategory: null }] }),
    overview: () => of({ at, since: at, deliveries: [{ channel: 'email', status: 'failed', count: 2 }],
      failingIntegrations: [{ integration: 'hooks', failed: 1, lastFailedAt: at, lastError: null }], openStorms: 1, unfinished: 1 }),
    storms: () => of([{ id: 's1', route: 'r', startedAt: at, endedAt: null, peak: 5, digested: 3 }]),
    delivery: () => of({ delivery, destinationSnapshot: 'ops', templateVersion: 1, locale: 'en', rendererVersion: '1', providerMessageId: null,
      items: [{ recipientId: 'r1', kind: 'route', namedAs: 'ops', route: 'r', resolver: 'local' }],
      attempts: [{ number: 1, at, outcome: 'permanentFailure', category: 'provider', integration: 'hooks', statusCode: 500, durationMs: 10, error: 'boom', providerMessageId: null }] }),
    notification: () => of({ ...notification, idempotencyKey: 'k', labels: {}, links: {}, expiresAt: null,
      deliveries: [{ id: 'd1', channel: 'email', destinationKey: 'ops', status: 'failed', attempts: 1, failureCategory: null, createdAt: at, completedAt: null }] }),
    correlation: () => of({ key: 'k', state: 'open', acknowledgedBy: null, acknowledgedAt: null, resolvedAt: null, resolvedBy: null, outcome: null, reopenedAt: null,
      createdAt: at, lastRequestAt: at, notifications: [{ id: 'n1', requestId: 'n1', type: 'a.b', state: 'planned', createdAt: at }], recipients: { planned: 1 }, deliveries: { failed: 1 } }),
    integrations: () => of([integration]),
    providers: () => of([{ channel: 'webhook', kind: 'webhook', signs: true, registersCallbacks: false }]),
    routes: () => of([{ key: 'r', match: { type: 'a.*' }, targets: ['hooks/ops'], enabled: true, managedBy: 'api', updatedAt: at }]),
    escalationPolicies: () => of([{ key: 'p', steps: [{ afterMinutes: 5, recipients: [{ kind: 'route' }] }], stopOnAcknowledge: true, managedBy: 'api', updatedAt: at }]),
    allowlist: () => of([{ destination: '10.0.0.1', ports: [443], managedBy: 'api', updatedAt: at }]),
    types: () => of([{ key: 'a.b', name: 'AB', version: 1, application: 'app', channels: [{ channel: 'email', declared: true, overridden: true }] }]),
    settings: () => of({ stormThreshold: null, defaultStormThreshold: 60, requestRetentionDays: null, defaultRequestRetentionDays: 30,
      contentRetentionDays: null, defaultContentRetentionDays: 7, updatedAt: null }),
    type: () => of({ key: 'a.b', application: 'app', version: 1, name: 'AB', category: 'c', displayGroup: 'g', group: 'g', groupChosen: true, priority: 'normal',
      mandatory: false, externalRecipients: false, inbox: true, correlation: '', schema: {}, serviceType: false, versions: [],
      channels: [{ channel: 'email', declared: true, overridden: true, locales: [{ locale: 'en', declared: true, overridden: true }] }] }),
    template: () => of({ type: 'a.b', typeVersion: 1, channel: 'email', locale: 'en', application: 'x', tenant: 'y', tenantVersion: 2, updatedAt: at }),
  };
  const api = { ...fixtures, displayGroups: () => of([]) };
  const embeddedUrl = (path: string) => `/notifications/${path.replace(/:\w+/g, 'x')}`;
  const pages: [string, Type<unknown>, Record<string, unknown>][] = [
    ['overview', OverviewPage, {}], ['deliveries', DeliveriesPage, {}], ['deliveries/:id', DeliveryPage, { id: 'd1' }],
    ['notifications', NotificationsPage, {}], ['notifications/:id', NotificationPage, { id: 'n1' }], ['correlations', CorrelationsPage, {}],
    ['correlations/:application/:key', CorrelationPage, { application: 'app', key: 'k' }], ['storms', StormsPage, {}],
    ['integrations', IntegrationsPage, {}], ['integrations/:key', IntegrationPage, { key: 'hooks' }], ['routes', RoutesPage, {}], ['mutes', MutesPage, {}],
    ['escalation-policies', EscalationPoliciesPage, {}], ['allowlist', AllowlistPage, {}], ['types', TypesPage, {}], ['types/:key', TypePage, { key: 'a.b' }],
    ['settings', SettingsPage, {}],
  ];

  it('covers every embedded page id', () => {
    const ids = new Set(pages.map(([path]) => path.split('/')[0]));
    expect([...ids].sort()).toEqual([...NOTIFICATIONS_ADMIN_PAGES.embedded].sort());
  });

  for (const [path, page, inputs] of pages) {
    it(`embedded_every_page_shows_no_tenant: ${path}`, async () => {
      const f = await render(page, api, { tenantId: LOCAL, ...inputs }, undefined, true);
      // Each page has its rows and links, so the links the pages build are checked too.
      expect(root(f).querySelectorAll('a[href]').length + root(f).querySelectorAll('table td').length, path).toBeGreaterThan(0);
      expectNoTenant(root(f), TestBed.inject(Router));
    });

    it(`embedded_old_link_to_every_page_lands_without_the_tenant: ${path}`, async () => {
      const router = routed(embeddedAccess());
      // The old overview link is `tenants/{id}`, which goes to the home, and from there to the overview (the query is not kept).
      const rest = path === 'overview' ? '' : `/${embeddedUrl(path).replace('/notifications/', '')}`;
      const query = path === 'overview' ? '' : '?x=1';
      await router.navigateByUrl(`/notifications/tenants/${LOCAL}${rest}${query}`);
      expect(router.url).toBe(`${embeddedUrl(path)}${query}`);
    });
  }

  async function mutesConfirm(embedded: boolean) {
    const f = await render(MutesPage, api, {}, undefined, embedded);
    await click(f, 'mute-new');
    (f.componentInstance as unknown as { draft: { everything: boolean } }).draft.everything = true;
    await settle(f);
    await submitForm(f, 'mute-form');
    return root(f);
  }

  it('embedded_mutes_confirm_step_says_nothing_of_a_tenant', async () => {
    const el = await mutesConfirm(true);
    expect(el.textContent).toContain('Mute every notification?');
    expectNoTenant(el, TestBed.inject(Router));
  });

  it('service_mutes_confirm_step_keeps_its_wording', async () => {
    const text = (await mutesConfirm(false)).textContent;
    expect(text).toContain('Mute every notification for this tenant?');
    expect(text).toContain('Nothing the tenant is sent will reach anyone');
  });

  for (const embedded of [true, false]) {
    const mode = embedded ? 'embedded' : 'service';
    const noTargets = () => render(RoutesPage, { ...api, integrations: () => of([]) }, {}, undefined, embedded);
    it(`${mode}_routes_without_targets_wording`, async () => {
      const f = await noTargets();
      await click(f, 'route-new');
      expect(root(f).textContent).toContain(embedded ? 'this workspace has none yet' : 'this tenant has none yet');
    });

    it(`${mode}_missing_channel_wording`, async () => {
      const f = await render(IntegrationPage, api, { key: 'gone' }, undefined, embedded);
      expect(root(f).textContent).toContain(embedded ? 'in this workspace' : 'in this tenant');
    });

    it(`${mode}_types_and_notification_wording`, async () => {
      const types = root(await render(TypesPage, api, {}, undefined, embedded));
      expect(types.textContent).toContain(embedded
        ? "What your applications send. A type's templates are the application's; you can put your own over them."
        : "What the tenant's applications send. A type's templates are the application's; the tenant can put its own over them.");
      expect(types.querySelector(`[title="${embedded ? 'You have your own' : 'The tenant has its own'}"]`)).not.toBeNull();
      const note = root(await render(NotificationPage, api, { id: 'n1' }, undefined, embedded));
      expect(note.textContent).toContain(embedded ? "(their own, or the workspace's)" : "(their own, or the tenant's)");
      expect(note.textContent).toContain(embedded ? 'a workspace mute' : 'a tenant mute');
      const type = root(await render(TypePage, api, { key: 'a.b' }, undefined, embedded));
      expect(type.textContent).toContain(embedded ? 'Your own (version 2' : "The tenant's own (version 2");
    });
  }

  it('embedded_shell_has_no_tenant_bar', async () => {
    for (const tenants of [[{ id: LOCAL, name: 'Local' }], [{ id: LOCAL, name: 'Local' }, { id: OTHER, name: 'Other' }]]) {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [
        provideRouter([]),
        options(true),
        { provide: AccessService, useValue: { load: () => of(embeddedAccess(tenants)) } },
      ] });
      const f = TestBed.createComponent(TenantShellPage);
      f.componentRef.setInput('tenantId', LOCAL);
      f.detectChanges();
      expect(f.nativeElement.querySelector('[data-testid="tenant-bar"]')).toBeNull();
      expect(f.nativeElement.querySelector('.na-tenant-page')).not.toBeNull();
      expectNoTenant(f.nativeElement, TestBed.inject(Router));
    }
  });

  for (const embedded of [true, false]) {
    it(`${embedded ? 'embedded' : 'service'}_needs_role_wording`, () => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [options(embedded)] });
      const text = (role?: 'admin' | 'operator') => {
        const f = TestBed.createComponent(NeedsRole);
        f.componentRef.setInput('allowed', false);
        if (role) f.componentRef.setInput('role', role);
        f.detectChanges();
        return (f.nativeElement as HTMLElement).textContent!.trim();
      };
      expect(text()).toBe(embedded ? 'Changing this needs the admin role.' : 'Changing this needs the tenant admin role.');
      expect(text('operator')).toBe('This needs the operator role.');
    });
  }

  async function mutesLine(embedded: boolean, silencesUrl?: string) {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [
      provideRouter([]), provideNoopAnimations(),
      { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications', embedded, silencesUrl } },
      { provide: NotificationsAdminApi, useValue: emptyApi },
      { provide: AccessService, useValue: { load: () => of(embeddedAccess([{ id: LOCAL, name: null }])) } },
    ] });
    const f = TestBed.createComponent(MutesPage);
    f.componentRef.setInput('tenantId', LOCAL);
    f.detectChanges();
    await settle(f);
    return root(f).querySelector<HTMLElement>('[data-testid="mutes-vs-silences"]');
  }

  it('embedded_mutes_points_to_silences', async () => {
    const linked = await mutesLine(true, 'https://host/observability/silences');
    expect(linked?.textContent?.replace(/\s+/g, ' ')).toContain('Stops one recipient or route from receiving; to stop an alert');
    expect(linked?.textContent?.replace(/\s+/g, ' ')).toContain('use Silences in Observability.');
    expect(linked?.querySelector('a')?.getAttribute('href')).toBe('https://host/observability/silences');
    const unlinked = await mutesLine(true);
    expect(unlinked?.textContent?.replace(/\s+/g, ' ')).toContain('use Silences in Observability');
    expect(unlinked?.querySelector('a')).toBeNull();
  });

  it('service_mutes_has_no_silences_line', async () => {
    expect(await mutesLine(false, 'https://host/observability/silences')).toBeNull();
  });
});

describe('embedded: no-access and refusals are plain', () => {
  function noAccess(reason: string, answer: unknown, embedded = true) {
    const router = routed(answer, embedded);
    const f = TestBed.createComponent(NoAccessPage);
    f.componentRef.setInput('reason', reason);
    f.detectChanges();
    return { f, router };
  }

  for (const reason of ['none', 'tenant', 'unknown', 'inactive', 'starting', 'platform', 'platform-only', 'page']) {
    it(`embedded_no_access_${reason}_names_no_tenant`, async () => {
      const { f, router } = noAccess(reason, embeddedAccess([]));
      await settle(f);
      expect(root(f).querySelector('p')).not.toBeNull();
      expectNoTenant(root(f), router);
    });
  }

  it('embedded_no_access_texts', async () => {
    const text = async (reason: string) => { const { f } = noAccess(reason, embeddedAccess([])); await settle(f); return root(f).querySelector('p')!.textContent!.trim(); };
    expect(await text('tenant')).toBe("This link isn't one you can open.");
    expect(await text('unknown')).toBe("This link isn't one you can open.");
    expect(await text('inactive')).toBe("Notifications aren't available right now.");
    expect(await text('starting')).toBe("Notifications aren't available right now.");
    expect(await text('none')).toBe("Your account can't administer notifications here. Ask an admin for access.");
  });

  it('embedded_refused_access_read_shows_plain_no_access', async () => {
    const { f, router } = noAccess('none', new HttpErrorResponse({ status: 403 }));
    await settle(f);
    expect(root(f).querySelector('p')).not.toBeNull();
    expectNoTenant(root(f), router);
  });

  it('embedded_api_down_shows_unavailable_without_tenant', async () => {
    const { f, router } = noAccess('none', new HttpErrorResponse({ status: 503 }));
    await settle(f);
    expect(root(f).querySelector('[data-testid="no-access-unavailable"]')).not.toBeNull();
    expectNoTenant(root(f), router);
  });

  it('service_no_access_keeps_its_tenant_text', async () => {
    const { f } = noAccess('tenant', serviceAccess(), false);
    await settle(f);
    expect(root(f).textContent).toContain("names a tenant you don't administer");
  });

  it('service_refused_access_read_keeps_its_tenant_text', async () => {
    const { f } = noAccess('none', new HttpErrorResponse({ status: 403 }), false);
    await settle(f);
    expect(root(f).textContent).toContain("doesn't administer the notifications of any tenant");
  });

  describe('embedded_refusals_plain', () => {
    /** The page's error text for the tenant API answering `status` with `body`, in a host that is embedded or not; and where the router went. */
    async function failed(embedded: boolean, status: number, body: object | string | null) {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [
        provideRouter([{ path: '**', children: [] }]), provideHttpClient(withInterceptorsFromDi()), provideHttpClientTesting(),
        provideNotificationsAdmin({ basePath: '/notifications', embedded, signedIn: () => of('u1') }),
      ] });
      const control = TestBed.inject(HttpTestingController);
      const errors: unknown[] = [];
      TestBed.inject(HttpClient).get('/api/v1/tenants/x/deliveries/d1').subscribe({ error: e => errors.push(e) });
      control.expectOne('/api/v1/tenants/x/deliveries/d1').flush(body, { status, statusText: 'x' });
      await new Promise(resolve => setTimeout(resolve, 10));
      return { text: problemText(errors[0]), router: TestBed.inject(Router) };
    }
    const named = '<b>tenant</b> 0193f0aa is not yours';

    for (const [status, code] of [[403, 'tenant_forbidden'], [403, 'tenant_inactive'], [503, 'tenant_starting']] as const) {
      it(`${status} ${code} with a detail naming the tenant: plain text, and the router goes to no-access`, async () => {
        const { text, router } = await failed(true, status, { code, detail: named, status });
        expect(text).not.toMatch(/tenant/i);
        expect(router.url).toContain('/notifications/no-access?reason=');
        expect(router.url).not.toMatch(/tenant/i);
      });
    }

    it('a 404 whose detail names the tenant says the item is not here', async () => {
      const { text } = await failed(true, 404, { status: 404, title: 'Not found', detail: 'There is no delivery d1 in this tenant.' });
      expect(text).toBe("That item doesn't exist here.");
    });

    it('a 403 and a 404 with no body at all are plain', async () => {
      expect((await failed(true, 403, null)).text).toBe("You don't have access to this.");
      expect((await failed(true, 404, null)).text).toBe("That item doesn't exist here.");
    });

    it('a 403 with only a title, or a body that is a string, is plain', async () => {
      expect((await failed(true, 403, { title: 'Forbidden', status: 403 })).text).toBe("You don't have access to this.");
      expect((await failed(true, 403, 'Forbidden')).text).toBe("You don't have access to this.");
    });

    it('a detail that does not name a tenant is kept', async () => {
      expect((await failed(true, 404, { detail: 'There is no delivery d1.' })).text).toBe('There is no delivery d1.');
    });

    // Angular's message for an error with no body names the request URL, which has the tenant id.
    for (const status of [500, 502, 504]) {
      it(`a ${status} with an empty body shows no URL, id or tenant`, async () => {
        const { text } = await failed(true, status, null);
        expect(text).toBe("The notifications service didn't answer. Try again.");
        expect(text).not.toMatch(/tenant|api\/v1|http/i);
      });
    }

    it('service mode keeps the server detail and its own fallback', async () => {
      expect((await failed(false, 403, { code: 'tenant_forbidden', detail: named })).text).toBe(named);
      expect((await failed(false, 404, { detail: 'There is no delivery d1 in this tenant.' })).text).toBe('There is no delivery d1 in this tenant.');
      expect((await failed(false, 403, null)).text).toBe("You don't administer this tenant.");
    });
  });
});
