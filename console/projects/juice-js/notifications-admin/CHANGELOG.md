# @juice-js/notifications-admin

## 0.5.4

From the Pavellis Observability 2.2 UX pass. No API or option changes.

- **Templates in a monospace font.** A type's template editor and its preview data are edited in JetBrains Mono (Consolas, monospace), as
  `.na-code` always meant: Material's `font: inherit` on its inputs won before.
- **Deliveries on a narrow screen** (600 px and under): the seven filters fold behind a **Filters** button that says how many are in force
  ("Filters (2)"), so the list starts on the first screen. Wider, the form shows as before. A delivery's short id stays on one line.

## 0.5.3

**A delivery to an inbox, in an embedded host** (Pavellis Observability). The delivery page read the inbox's subscriber, for its name, and linked
to its page, but an embedded host has no Subscribers page: the read was a 404 on every inbox delivery, and the link led nowhere. The page now
reads and links the subscriber only where the deployment has the Subscribers page, and shows the id as text otherwise.

## 0.5.2

The `@juice-js/layout` and `@juice-js/core` peers admit the 3.1 prereleases: `^2.5.0 || ^3.0.0-alpha.0 || ^3.1.0-alpha.0` (#93). A host
on juice-layout 3.1.0-alpha.3 failed `npm install` with ERESOLVE: a prerelease satisfies a range only through a bound with the same
major.minor.patch, so `^3.0.0-alpha.0` (and `>=3.0.0-alpha.0 <4.0.0-0` too) admits no `3.1.0-alpha.N`. Stable 3.x was and is
admitted. A later minor's prereleases need their own entry.

**Inbox** on a type's page (#105): "yes", or "no: email, chat and other channels only" for a type declared with `inbox: false`
(Juice.Notifications 0.5.0). An API before 0.5.0 doesn't send the field, and the page shows "yes", as that API delivers it.

## 0.5.1

Delivery channels, from the Pavellis Observability 2.1 UX re-audit (#88, #89, #90). No API or option changes.

- **Delete only what can be deleted** (#90). A channel any delivery went through has no Delete…: the button is off, with the reason beside it
  ("Deliveries went through this channel, so it stays for their history: untick Enabled and save to stop it."). Before, the page asked
  "Delete …?" and the API then refused it (409 `integration_in_use`). The page reads one delivery of the channel to know.
- **"Channel", not "integration"** (#88). The channels list heads its key column **Channel** and shows one **Kind** ("Webhook",
  "Email (SMTP)") in place of Channel and Provider, which repeated each other; the channel page's header and New channel's provider list say
  the kind the same way. Overview's card is **Failing channels**. Deliveries has one **Channel** column (the channel, its type under it) and
  the filters **Channel** and **Channel type**; a delivery's page says Channel. URLs (`/integrations/<key>`) don't change.
- **Keyboard focus** (#89). An inline Delete…/Remove… confirmation (channel, target, route, allowlist entry) focuses its Keep, and Keep
  returns focus to the button that opened it; after a delete, focus goes to New route, Add a target or Allow a destination. Allow a destination
  and Edit focus the form's first field; Cancel and Save return focus. A new channel's page focuses "Route alerts to it" (or Add a target).
- **The channel form** (#90). Secret reference is marked required, and checked with the other fields, when the provider signs what it sends.
- **"Route alerts to it"** (#90) stays on a channel's page while no route sends to any of its targets, not only right after Create.
- **Errors and counts** (#90). A 5xx whose problem has only a title reads "The service is unavailable (503)." (or "The service failed
  (500).") rather than "Service Unavailable"; a paged list in error doesn't show "0 shown".
- **Narrow screens** (#90). Channel keys, secret references, route keys and a delivery's channel don't wrap at 390 px.
- **A delivery's destination** (#90) is said in words ("Subscriber Erin's inbox", linked; "Target ops: https://…"), not the stored JSON.
- "Delete hooks and its 1 target?" (no "target(s)").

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
