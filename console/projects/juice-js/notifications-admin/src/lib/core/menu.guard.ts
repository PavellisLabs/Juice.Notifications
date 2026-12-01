import { Injectable, inject } from '@angular/core';
import { NOTIFICATIONS_ADMIN_ADMIN_ROLES, NOTIFICATIONS_ADMIN_ROLES } from './options';

/**
 * Whether the menu shows the notifications entries (`canDisplay: [NotificationsAdminMenuGuard]`). A class, not a function: juice-core's
 * filterMenu treats a function as a class (Angular's Type is Function) and injects it, which is NG0201 on every page of a host, and it
 * runs once when the menu is built, so the answer must be known at once: the roles the host's own sign-in holds (the setup's `roles`),
 * never the access read.
 *
 * Someone with none of the admin roles (a viewer) sees no entries, each of which would land on "No access here". When the host gives no
 * roles, or has no token yet, the menu is shown: the pages still refuse what the user may not open.
 */
@Injectable({ providedIn: 'root' })
export class NotificationsAdminMenuGuard {
  private readonly roles = inject(NOTIFICATIONS_ADMIN_ROLES, { optional: true });
  private readonly adminRoles = inject(NOTIFICATIONS_ADMIN_ADMIN_ROLES);

  canDisplay(): boolean {
    const held = this.roles?.();
    if (!held) return true;
    return held.some(role => this.adminRoles.includes(role));
  }
}
