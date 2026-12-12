import { HTTP_INTERCEPTORS } from '@angular/common/http';
import { EnvironmentProviders, InjectionToken, makeEnvironmentProviders } from '@angular/core';
import { provideJuiceIcons } from '@juice-js/icons';
import { Bell, BellOff, Cable, CloudLightning, FileText, LayoutDashboard, LayoutList, Link, Megaphone, Route, Send, Settings, Shapes, Shield,
  Siren, Trash2, Truck, User, Users, UsersRound, UserSearch, X } from 'lucide';
import { Observable } from 'rxjs';
import { TenantRefusalInterceptor } from './tenant-refusal.interceptor';

/** How the host app mounts the Notifications Console pages. */
export interface NotificationsAdminOptions {
  /** The Juice.Notifications API origin; empty when the API serves the app (same origin). */
  apiBase: string;
  /** Where the host mounts {@link NOTIFICATIONS_ADMIN_ROUTES}: `/` for the whole app, or a path such as `/notifications`. */
  basePath: string;
  /**
   * The host is a product's own console: one workspace, and no tenant in its pages, URLs or words (the routes `{base}/{page}`; a link
   * `{base}/tenants/{id}/…` goes to the same page without it). False: the multi-tenant service.
   */
  embedded: boolean;
  /** An embedded host's Silences page (Observability's), linked from Mutes; the host knows where it mounts it. */
  silencesUrl?: string;
}

/** What {@link provideNotificationsAdmin} takes: the options, and how the pages know the user is signed in. */
export interface NotificationsAdminSetup extends Partial<NotificationsAdminOptions> {
  /**
   * Called once, in an injection context (it may `inject()` the host's sign-in service). Returns a cold observable that emits, on each
   * subscription, the signed-in user's id (the token's subject) once there is a token the API accepts: at once when there is one, else
   * when sign-in or a refresh brings it. The pages read nothing before, and read again when the user changes. Required: without it a page
   * would ask the API before sign-in completes, be refused, and say the access couldn't be read.
   */
  signedIn: () => Observable<string>;
  /**
   * Optional; called once, in an injection context. Returns a function that gives, at once (no request), the roles the signed-in user
   * holds, or null while that isn't known (no token yet). With it, the menu hides the notifications entries from someone with none of
   * `adminRoles` (they would each land on "No access here"). Without it the menu is always shown.
   */
  roles?: () => () => readonly string[] | null;
  /** The roles that administer something: the service's tenant and platform admins by default. Only read with `roles`. */
  adminRoles?: readonly string[];
}

/** The service's roles that administer: a tenant's notifications, or the platform. */
export const DEFAULT_ADMIN_ROLES: readonly string[] = ['notifications-tenant-admin', 'notifications-platform-admin'];

/** How the menu guard reads the signed-in user's roles, synchronously ({@link NotificationsAdminSetup.roles}). */
export const NOTIFICATIONS_ADMIN_ROLES = new InjectionToken<() => readonly string[] | null>('NOTIFICATIONS_ADMIN_ROLES');

/** The roles that show the menu ({@link NotificationsAdminSetup.adminRoles}). */
export const NOTIFICATIONS_ADMIN_ADMIN_ROLES = new InjectionToken<readonly string[]>('NOTIFICATIONS_ADMIN_ADMIN_ROLES', {
  providedIn: 'root',
  factory: () => DEFAULT_ADMIN_ROLES,
});

export const NOTIFICATIONS_ADMIN_OPTIONS = new InjectionToken<NotificationsAdminOptions>('NOTIFICATIONS_ADMIN_OPTIONS', {
  providedIn: 'root',
  factory: () => ({ apiBase: '', basePath: '/', embedded: false }),
});

/** The signed-in user's id, as {@link NotificationsAdminSetup.signedIn} gives it. No default: a host must say how sign-in is known. */
export const NOTIFICATIONS_ADMIN_SIGNED_IN = new InjectionToken<Observable<string>>('NOTIFICATIONS_ADMIN_SIGNED_IN');

/** The icons the pages and the menu (notificationsAdminMenus) name. */
export const NOTIFICATIONS_ADMIN_ICONS = {
  x: X, 'trash-2': Trash2, 'layout-dashboard': LayoutDashboard, send: Send, bell: Bell, link: Link, 'cloud-lightning': CloudLightning,
  truck: Truck, cable: Cable, route: Route, 'bell-off': BellOff, siren: Siren, shield: Shield, 'file-text': FileText, shapes: Shapes,
  'layout-list': LayoutList, users: Users, user: User, 'users-round': UsersRound, megaphone: Megaphone, 'user-search': UserSearch,
  settings: Settings,
};

/**
 * Configures the pages: where the API is, where the host mounted the routes, and how they know who is signed in. Also registers the
 * interceptor that sends a refused tenant (unknown, not active) to the no-access page: the host's HttpClient takes DI interceptors
 * (`provideHttpClient(withInterceptorsFromDi())`), and the icons the pages and the menu draw.
 */
export function provideNotificationsAdmin(setup: NotificationsAdminSetup): EnvironmentProviders {
  return makeEnvironmentProviders([
    provideJuiceIcons(NOTIFICATIONS_ADMIN_ICONS),
    { provide: HTTP_INTERCEPTORS, useClass: TenantRefusalInterceptor, multi: true },
    {
      provide: NOTIFICATIONS_ADMIN_OPTIONS,
      useValue: { apiBase: setup.apiBase ?? '', basePath: setup.basePath ?? '/', embedded: setup.embedded ?? false,
        silencesUrl: setup.silencesUrl } satisfies NotificationsAdminOptions,
    },
    { provide: NOTIFICATIONS_ADMIN_SIGNED_IN, useFactory: setup.signedIn },
    ...(setup.roles ? [{ provide: NOTIFICATIONS_ADMIN_ROLES, useFactory: setup.roles }] : []),
    ...(setup.adminRoles ? [{ provide: NOTIFICATIONS_ADMIN_ADMIN_ROLES, useValue: setup.adminRoles }] : []),
  ]);
}

/** `/notifications/` → `/notifications`; `` and `/` → `/`. */
export function normalizeBasePath(basePath: string): string {
  const trimmed = basePath.trim().replace(/^\/+|\/+$/g, '');
  return trimmed ? `/${trimmed}` : '/';
}

/** A path under the mount: `under('/', 'tenants')` → `/tenants`; `under('/n', '')` → `/n`. */
export function under(basePath: string, path: string): string {
  const base = normalizeBasePath(basePath);
  return base === '/' ? `/${path}` : path ? `${base}/${path}` : base;
}
