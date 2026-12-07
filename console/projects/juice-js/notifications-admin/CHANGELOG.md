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

Also since 0.3.0 (0.3.1 and 0.4.0 were alphas only), in both modes:

- Role-gated actions are shown disabled with the reason, not hidden (#73, #81). On every page, a control the user's role doesn't allow stays
  in the tab order (`aria-disabled`) and does nothing, and points at one visible reason line. Retry and Replay show "This needs the operator
  role." to a reader without the operate right (#85).
- Route setup in one pass (#70). New channel asks for the provider first and shows its settings as fields; the first target is added in the
  same form. "Route alerts to it" opens New route for the target, matching `*.alert.*`.
- Keyboard and small screens (#69): table scroll boxes are focusable, named regions; opening an inline form focuses its first field, and
  closing it returns focus to the control that opened it; the Types column no longer wraps at 390 px.
