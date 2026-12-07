import { inject } from '@angular/core';
import { CanActivateChildFn, CanActivateFn, CanMatchFn, ResolveFn, Router, UrlTree } from '@angular/router';
import { map } from 'rxjs';
import { Access, AccessService, hasPage } from './access.service';
import { NOTIFICATIONS_ADMIN_OPTIONS, normalizeBasePath, under } from './options';

/**
 * Why the no-access page is shown: nothing to administer, not the user's tenant (or not a tenant id), the platform's pages without being a
 * platform admin, or the access couldn't be read; or, from the API's tenant refusals, a tenant the deployment doesn't know, one not active,
 * or one still starting; or a page this deployment doesn't have (`page`: an embedded host has no people pages).
 */
export type NoAccessReason = 'none' | 'tenant' | 'platform-only' | 'unavailable' | 'unknown' | 'inactive' | 'starting' | 'page';

/** The no-access page, saying why, with the link the user opened (its "try again" goes back there). */
function noAccess(router: Router, base: string, access: Access, reason: NoAccessReason, returnUrl: string): UrlTree {
  const tree = router.parseUrl(under(base, 'no-access'));
  tree.queryParams = { reason: access.unavailable ? 'unavailable' : reason, returnUrl };
  return tree;
}

/**
 * The Console's home: the tenant being worked in (or the first the user administers); for a platform admin with none yet (no tenant has a
 * linked application), the applications, where one is linked; else the no-access page.
 */
export const homeGuard: CanActivateFn = (_, state) => {
  const access = inject(AccessService);
  const router = inject(Router);
  const { basePath: base, embedded } = inject(NOTIFICATIONS_ADMIN_OPTIONS);
  return access.load().pipe(map(a => {
    const tenant = access.pick(a);
    if (tenant) return router.parseUrl(under(base, embedded ? 'overview' : `tenants/${tenant}`));
    return a.platformAdmin && !embedded ? router.parseUrl(under(base, 'applications')) : noAccess(router, base, a, 'none', state.url);
  }));
};

/**
 * A menu link (`go/deliveries`): the same page in the tenant being worked in. The menu is one list for every tenant, so its links name no
 * tenant; the URL a page ends up on always does (phase-4c-plan p4c-d2).
 */
export const goGuard: CanActivateFn = (route, state) => {
  const access = inject(AccessService);
  const router = inject(Router);
  const { basePath: base, embedded } = inject(NOTIFICATIONS_ADMIN_OPTIONS);
  // The wildcard under `go`: its segments are the page's path.
  const page = route.url.map(s => s.path).join('/');
  return access.load().pipe(map(a => {
    const tenant = access.pick(a);
    if (!tenant) return noAccess(router, base, a, 'none', state.url);
    const tree = router.parseUrl(under(base, embedded ? page : `tenants/${tenant}/${page}`));
    tree.queryParams = route.queryParams;
    return tree;
  }));
};

/** A tenant's pages: only one the user administers (the API refuses the rest anyway); it becomes the tenant being worked in. */
export const tenantGuard: CanActivateFn = (route, state) => {
  const access = inject(AccessService);
  const router = inject(Router);
  const base = inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath;
  return access.load().pipe(map(a => {
    const tenant = access.resolve(a, route.paramMap.get('tenantId'));
    if (!tenant) return noAccess(router, base, a, 'tenant', state.url);
    access.use(tenant);
    return true;
  }));
};

/**
 * An embedded host's link `{base}/tenants/{id}/…` (an old bookmark): the same link without those two segments, its query and fragment kept.
 * The id is not checked: the host has one workspace, and the API still decides what the user may open.
 */
export const legacyTenantGuard: CanActivateFn = (_, state) => {
  const router = inject(Router);
  const tree = router.parseUrl(state.url);
  const group = tree.root.children['primary'];
  const at = normalizeBasePath(inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath).split('/').filter(Boolean).length;
  // A trailing slash is an empty last segment, which no page matches.
  group.segments = group.segments.filter((s, i) => s.path && (i < at || i > at + 1));
  return tree;
};

/** An embedded host's tenant pages, at `{base}/{page}`: the tenant is the one the access answer lists ({@link embeddedTenant}). */
export const embeddedGuard: CanActivateFn = (_, state) => {
  const access = inject(AccessService);
  const router = inject(Router);
  const base = inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath;
  return access.load().pipe(map(a => access.pick(a) ? true : noAccess(router, base, a, 'none', state.url)));
};

/** The embedded host's tenant, from the access answer only. */
export const embeddedTenant: ResolveFn<string> = () => {
  const access = inject(AccessService);
  return access.load().pipe(map(a => access.pick(a) ?? ''));
};

/** Whether the host is a product's own console ({@link NotificationsAdminOptions.embedded}): the routes only it has, or only the service. */
export const embeddedHost: CanMatchFn = () => inject(NOTIFICATIONS_ADMIN_OPTIONS).embedded;
export const serviceHost: CanMatchFn = () => !inject(NOTIFICATIONS_ADMIN_OPTIONS).embedded;

/** The platform's pages (applications): platform admins only, as the API requires. */
export const platformGuard: CanActivateFn = (_, state) => {
  const access = inject(AccessService);
  const router = inject(Router);
  const base = inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath;
  return access.load().pipe(map(a => a.platformAdmin || noAccess(router, base, a, 'platform-only', state.url)));
};

/**
 * A tenant page the deployment has (phase 5, M44): its route's `data.page` (an id of `NOTIFICATIONS_ADMIN_PAGES`) must be in the access
 * read's `pages`, else the no-access page says it isn't part of this deployment. The menu shows only those pages; this covers a link.
 */
export const pageGuard: CanActivateChildFn = (route, state) => {
  const page = route.data['page'] as string | undefined;
  if (!page) return true;
  const access = inject(AccessService);
  const router = inject(Router);
  const base = inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath;
  return access.load().pipe(map(a => a.unavailable ? noAccess(router, base, a, 'unavailable', state.url)
    : hasPage(a, page) || noAccess(router, base, a, 'page', state.url)));
};
