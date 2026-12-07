import { Routes } from '@angular/router';
import { Menus } from '@juice-js/core';
import { embeddedGuard, embeddedHost, embeddedTenant, goGuard, homeGuard, legacyTenantGuard, pageGuard, platformGuard, serviceHost, tenantGuard } from './core/guards';
import { NotificationsAdminMenuGuard } from './core/menu.guard';
import { under } from './core/options';

function page(path: string, title: string, load: Routes[number]['loadComponent'], id?: string): Routes[number] {
  return { path, title: `${title} · Juice Notifications`, loadComponent: load, ...(id ? { data: { page: id } } : {}) };
}

/** The tenant's pages, as the service has them under `tenants/:tenantId`; an embedded host has the same ones with the overview at `overview`. */
const TENANT_PAGES: Routes = [
  page('', 'Overview', () => import('./pages/overview.page').then(m => m.OverviewPage), 'overview'),
  page('deliveries', 'Deliveries', () => import('./pages/deliveries.page').then(m => m.DeliveriesPage), 'deliveries'),
  page('deliveries/:id', 'Delivery', () => import('./pages/delivery.page').then(m => m.DeliveryPage), 'deliveries'),
  page('notifications', 'Notifications', () => import('./pages/notifications.page').then(m => m.NotificationsPage), 'notifications'),
  page('notifications/:id', 'Notification', () => import('./pages/notification.page').then(m => m.NotificationPage), 'notifications'),
  page('correlations', 'Correlations', () => import('./pages/correlations.page').then(m => m.CorrelationsPage), 'correlations'),
  // Keys are per application: the application, then the key (a slash in it encoded in its segment).
  page('correlations/:application/:key', 'Correlation', () => import('./pages/correlation.page').then(m => m.CorrelationPage), 'correlations'),
  page('storms', 'Storms', () => import('./pages/storms.page').then(m => m.StormsPage), 'storms'),
  page('integrations', 'Delivery channels', () => import('./pages/integrations.page').then(m => m.IntegrationsPage), 'integrations'),
  page('integrations/:key', 'Integration', () => import('./pages/integration.page').then(m => m.IntegrationPage), 'integrations'),
  page('routes', 'Routes', () => import('./pages/routes.page').then(m => m.RoutesPage), 'routes'),
  page('mutes', 'Mutes', () => import('./pages/mutes.page').then(m => m.MutesPage), 'mutes'),
  page('escalation-policies', 'Escalation policies', () => import('./pages/escalation-policies.page').then(m => m.EscalationPoliciesPage), 'escalation-policies'),
  page('allowlist', 'Destination allowlist', () => import('./pages/allowlist.page').then(m => m.AllowlistPage), 'allowlist'),
  page('types', 'Types', () => import('./pages/types.page').then(m => m.TypesPage), 'types'),
  page('types/:key', 'Type', () => import('./pages/type.page').then(m => m.TypePage), 'types'),
  page('display-groups', 'Display groups', () => import('./pages/display-groups.page').then(m => m.DisplayGroupsPage), 'display-groups'),
  page('subscribers', 'Subscribers', () => import('./pages/subscribers.page').then(m => m.SubscribersPage), 'subscribers'),
  page('subscribers/:id', 'Subscriber', () => import('./pages/subscriber.page').then(m => m.SubscriberPage), 'subscribers'),
  page('groups', 'Groups', () => import('./pages/groups.page').then(m => m.GroupsPage), 'groups'),
  page('topics', 'Topics', () => import('./pages/topics.page').then(m => m.TopicsPage), 'topics'),
  page('resolvers', 'Resolvers', () => import('./pages/resolvers.page').then(m => m.ResolversPage), 'resolvers'),
  page('settings', 'Settings', () => import('./pages/settings.page').then(m => m.SettingsPage), 'settings'),
];

/**
 * The Console's pages (phase-4c-plan §4). A tenant's pages sit under `tenants/:tenantId`; the home and the menu's `go/…` links lead to the
 * tenant being worked in. An embedded host has one tenant and none in its URLs: its pages sit at the mount itself (`{base}/deliveries`),
 * the tenant being the access answer's (W-60), and a link naming one is sent there. Which of the two sets applies is the host's
 * `embedded` option ({@link provideNotificationsAdmin}), known before anything is read. The host mounts them at its `basePath` (see
 * {@link provideNotificationsAdmin}), adds sign-in in front of each, and routes with `paramsInheritanceStrategy: 'always'` and
 * `bindToComponentInputs` (pages read the tenant id as an input).
 */
export const NOTIFICATIONS_ADMIN_ROUTES: Routes = [
  { path: '', pathMatch: 'full', canActivate: [homeGuard], children: [] },
  page('no-access', 'No access', () => import('./pages/no-access.page').then(m => m.NoAccessPage), 'no-access'),
  { path: 'go', children: [{ path: '**', canActivate: [goGuard], children: [] }] },
  // The platform's, outside any tenant: platform admins only (reached from the tenant bar, or the home when no tenant is linked yet).
  { ...page('applications', 'Applications', () => import('./pages/applications.page').then(m => m.ApplicationsPage)), canActivate: [platformGuard] },
  { ...page('applications/:key', 'Application', () => import('./pages/application.page').then(m => m.ApplicationPage)), canActivate: [platformGuard] },
  {
    path: 'tenants/:tenantId',
    canMatch: [serviceHost],
    canActivate: [tenantGuard],
    // Each page names its id (NOTIFICATIONS_ADMIN_PAGES): one the deployment doesn't have (an embedded host's people) is no-access.
    canActivateChild: [pageGuard],
    loadComponent: () => import('./pages/tenant-shell.page').then(m => m.TenantShellPage),
    children: TENANT_PAGES,
  },
  // An old link `tenants/{id}/…` (any case, a trailing slash): sent on to the page without the tenant.
  {
    matcher: segments => segments.length > 1 && segments[0].path === 'tenants' ? { consumed: segments } : null,
    canMatch: [embeddedHost], canActivate: [legacyTenantGuard], children: [],
  },
  {
    path: '',
    canMatch: [embeddedHost],
    canActivate: [embeddedGuard],
    canActivateChild: [pageGuard],
    resolve: { tenantId: embeddedTenant },
    loadComponent: () => import('./pages/tenant-shell.page').then(m => m.TenantShellPage),
    children: TENANT_PAGES.map(r => r.path === '' ? { ...r, path: 'overview' } : r),
  },
];

/**
 * The side menu (juice-layout), linking under `basePath`. Tenant pages link through `go/…`, so one menu serves every tenant. Investigation
 * first; configuration grouped after (phase-4c-plan §4). The platform's applications are not in it: the menu is the same for everyone and can't
 * follow the access read, so platform admins reach them from the tenant bar.
 *
 * `pages` (phase 5, M44): the page ids the deployment has (`NOTIFICATIONS_ADMIN_PAGES.embedded` for a host that embeds the pipeline); an
 * item outside them is dropped, and a group left empty with it. Without `pages`, every item stays. The menu is static (juice-layout doesn't
 * evaluate it again), so a link to a page the deployment lacks is still refused at runtime, by the page guard.
 * The menu follows only the `pages` the host passes: pass the same list as the server's `AdminPages` (embedded options); the page guard
 * refuses a page the server didn't offer.
 *
 * Delivery, Content and People are top-level groups, and every entry, group and child alike, carries
 * `canDisplay: [NotificationsAdminMenuGuard]`. The guard is a class (a function there is NG0201 on juice-core, which injects it) and reads
 * the signed-in user's roles, from the host's `provideNotificationsAdmin({ roles })`, each time the menu is built (not once at startup), so a
 * build after sign-in answers for the current user. A host that builds the menu before a token shows all of it; the pages still refuse
 * what the user may not open. juice-core before 2.4.2-alpha.4 applies `canDisplay` only to the children of a group and keeps an emptied
 * group; from that version it filters root entries and drops a group whose children are all hidden.
 */
export function notificationsAdminMenus(basePath = '/', order = 1, pages?: readonly string[]): Menus {
  const menus: Menus = [
    // The home leads to the tenant's overview (the home guard); the `go/…` links to `tenants/{id}/…` (the go guard): each entry lists the page
    // it lands on (`activePaths`, absolute, `*` = the tenant id), else the menu never marks it nor opens its group. Detail pages
    // (deliveries/:id…) sit under the path.
    { id: 'overview', label: 'Overview', icon: 'dashboard', routerLink: under(basePath, ''), activePaths: [landing(basePath, '')], shortcut: 'g o' },
    { id: 'deliveries', label: 'Deliveries', icon: 'outbox', routerLink: goLink(basePath, 'deliveries'), activePaths: [landing(basePath, 'deliveries')], shortcut: 'g d' },
    { id: 'notifications', label: 'Notifications', icon: 'notifications', routerLink: goLink(basePath, 'notifications'), activePaths: [landing(basePath, 'notifications')], shortcut: 'g n' },
    { id: 'correlations', label: 'Correlations', icon: 'link', routerLink: goLink(basePath, 'correlations'), activePaths: [landing(basePath, 'correlations')], shortcut: 'g c' },
    { id: 'storms', label: 'Storms', icon: 'thunderstorm', routerLink: goLink(basePath, 'storms'), activePaths: [landing(basePath, 'storms')] },
    group('notifications-admin-delivery', 'Delivery', 'send', [
      { id: 'integrations', label: 'Delivery channels', icon: 'cable', routerLink: goLink(basePath, 'integrations'), activePaths: [landing(basePath, 'integrations')], shortcut: 'g i' },
      { id: 'routes', label: 'Routes', icon: 'alt_route', routerLink: goLink(basePath, 'routes'), activePaths: [landing(basePath, 'routes')], shortcut: 'g r' },
      { id: 'mutes', label: 'Mutes', icon: 'notifications_paused', routerLink: goLink(basePath, 'mutes'), activePaths: [landing(basePath, 'mutes')] },
      { id: 'escalation-policies', label: 'Escalation policies', icon: 'escalator_warning', routerLink: goLink(basePath, 'escalation-policies'), activePaths: [landing(basePath, 'escalation-policies')] },
      { id: 'allowlist', label: 'Destination allowlist', icon: 'shield', routerLink: goLink(basePath, 'allowlist'), activePaths: [landing(basePath, 'allowlist')] },
    ]),
    group('notifications-admin-content', 'Content', 'article', [
      { id: 'types', label: 'Types', icon: 'category', routerLink: goLink(basePath, 'types'), activePaths: [landing(basePath, 'types')], shortcut: 'g t' },
      { id: 'display-groups', label: 'Display groups', icon: 'tab', routerLink: goLink(basePath, 'display-groups'), activePaths: [landing(basePath, 'display-groups')] },
    ]),
    group('notifications-admin-people', 'People', 'groups', [
      { id: 'subscribers', label: 'Subscribers', icon: 'person', routerLink: goLink(basePath, 'subscribers'), activePaths: [landing(basePath, 'subscribers')], shortcut: 'g s' },
      { id: 'groups', label: 'Groups', icon: 'group', routerLink: goLink(basePath, 'groups'), activePaths: [landing(basePath, 'groups')] },
      { id: 'topics', label: 'Topics', icon: 'campaign', routerLink: goLink(basePath, 'topics'), activePaths: [landing(basePath, 'topics')] },
      { id: 'resolvers', label: 'Resolvers', icon: 'person_search', routerLink: goLink(basePath, 'resolvers'), activePaths: [landing(basePath, 'resolvers')] },
    ]),
    { id: 'settings', label: 'Settings', icon: 'settings', routerLink: goLink(basePath, 'settings'), activePaths: [landing(basePath, 'settings')] },
  ];
  const kept = keep(menus, pages);
  return guarded(tenantless(kept).map((menu, index) => ({ ...menu, order: order + index })));
}

/** An embedded host's pages have no tenant in their path: each entry also marks `{base}/{page}` (the overview: `{base}/overview`), which a service host never has. */
function tenantless(menus: Menus): Menus {
  return menus.map(menu => ({
    ...menu,
    ...(menu.activePaths ? { activePaths: [...menu.activePaths, menu.activePaths[0].replace('/tenants/*', menu.id === 'overview' ? '/overview' : '')] } : {}),
    ...(menu.children ? { children: tenantless(menu.children) } : {}),
  }));
}

/** Every item, at every level, shown only where {@link NotificationsAdminMenuGuard} says so. */
function guarded(menus: Menus): Menus {
  return menus.map(menu => ({ ...menu, canDisplay: [NotificationsAdminMenuGuard], ...(menu.children ? { children: guarded(menu.children) } : {}) }));
}

/** The items whose id is in `pages` (all, without it); a group with none of its pages left goes, one with some links to its first left. */
function keep(menus: Menus, pages: readonly string[] | undefined): Menus {
  if (!pages) return menus;
  return menus.flatMap(menu => {
    if (!menu.children?.length) return pages.includes(menu.id) ? [menu] : [];
    const children = menu.children.filter(child => pages.includes(child.id));
    return children.length ? [{ ...menu, routerLink: children[0].routerLink, children }] : [];
  });
}

/**
 * A menu group, as Observability's: it links to its first page and keeps its pages' own links (`replaceChildRouterLink: false`); juice-layout
 * only opens and closes it on a click. Group ids carry a `notifications-admin-` prefix, as a host's own menu may sit beside them.
 */
function group(id: string, label: string, icon: string, children: Menus): Menus[number] {
  return { id, label, icon, routerLink: children[0].routerLink, replaceChildRouterLink: false, children };
}

// The page a `go/…` link lands on, for `MenuItem.activePaths`: landing('/', 'routes') is '/tenants/<any one segment>/routes'.
function landing(basePath: string, page: string): string {
  return under(basePath, page ? `tenants/*/${page}` : 'tenants/*');
}

/** The menu's link to a tenant page: `go(base, 'deliveries')` → `/go/deliveries`. */
export function goLink(basePath: string, page: string): string {
  return under(basePath, `go/${page}`);
}
