import { NgModule, inject } from '@angular/core';
import { RouterModule, Routes } from '@angular/router';
import { PageComponent, PageNotfoundComponent } from '@juice-js/layout';
import { MENUS, MenuModule } from '@juice-js/core';
import { AuthGuard } from '@juice-js/auth';
import { NOTIFICATIONS_ADMIN_ROUTES, NotificationsAdminMenuGuard, notificationsAdminMenus } from '@juice-js/notifications-admin';

/**
 * The Notifications Console is the admin pages (`@juice-js/notifications-admin`) mounted at the root of a juice-layout shell, each behind
 * sign-in. The pages' own guards run beside it: their access read waits for the token sign-in brings.
 */
const routes: Routes = [
  // Sign-in's own pages, outside the layout: the layout (and its menu, built once) is first made when someone is signed in, so the menu
  // can read their roles from the token (NotificationsAdminMenuGuard).
  { path: 'auth', loadChildren: () => import('@juice-js/auth').then(m => m.AuthRoutingModule) },
  {
    path: '',
    component: PageComponent,
    canActivate: [AuthGuard],
    children: [
      ...NOTIFICATIONS_ADMIN_ROUTES.map(route => ({ ...route, canActivate: [AuthGuard, ...(route.canActivate ?? [])] })),
      { path: '**', component: PageNotfoundComponent },
    ],
  },
];

@NgModule({
  imports: [
    // Pages read the tenant id (a parent's parameter) as an input.
    RouterModule.forRoot(routes, { bindToComponentInputs: true, paramsInheritanceStrategy: 'always' }),
    MenuModule.forRoot([]),
  ],
  providers: [
    // juice-core filters `canDisplay` only on the children of a group, never on a root menu: this app's menu is all root items, so it applies
    // the same guard itself, when the menu is first built. Someone with no admin role (a viewer) gets no entries, each of which would land on
    // "No access here".
    { provide: MENUS, multi: true, useFactory: () => (inject(NotificationsAdminMenuGuard).canDisplay() ? notificationsAdminMenus('/') : []) },
  ],
  exports: [RouterModule, MenuModule],
})
export class AppRoutingModule { }
