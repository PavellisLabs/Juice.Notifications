# @juice-js/notifications-admin

## 0.5.0

Single-tenant local console (W-60). New option `provideNotificationsAdmin({ basePath, embedded: true })` for a host that is a product's own
console (one workspace). **Hosts: set `embedded: true`.** Without it (the default) the pages are the multi-tenant service's, unchanged.
The option alone decides: the routes, links and words never depend on what the access API answers (its `mode` is not read for them).

With `embedded: true`:

- Tenant pages are at `{base}/{page}` (the overview at `{base}/overview`), not `{base}/tenants/{id}/{page}`. The tenant is the first one the
  access answer lists, bound to the pages' `tenantId` input; the URL never names it. Nothing is read from or written to
  `sessionStorage['notifications-admin.tenant']`.
- An old link `{base}/tenants/{id}/…` (any case, trailing slash) goes to the same page without it, keeping query and fragment; the id is not
  checked (one workspace; the API still decides what the user may open). `go/{page}` leads to `{base}/{page}`; `TenantLinkPipe` emits
  tenant-less links.
- No tenant bar. The no-access page, and a refusal the API sends for a tenant (403, `tenant_*`), say it plainly ("This link isn't one you can
  open.", "Notifications aren't available right now.", "You don't have access to this."), never with the server's own words.
- Wording: "your own", "workspace" (a workspace mute) in place of "the tenant's own", "a tenant mute" and the like. The reason by a control
  the user may not use reads "Changing this needs the admin role." ("…the tenant admin role." in the service).
- Mutes says how they differ from Observability's Silences; with the new option `silencesUrl` (the host's Silences page) "Silences" links
  there.

In both: `na-needs-role` takes `role: 'admin' | 'operator'` (default `admin`); the operator's reason is "This needs the operator role."
- `notificationsAdminMenus(base, order, pages)` also marks `{base}/{page}` as each entry's active path (a service host has no such page).
- Hosts: pass the same `pages` as before; links to `tenants/{id}/…` that a host built itself keep working (they redirect).
