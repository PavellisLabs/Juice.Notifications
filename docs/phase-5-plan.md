# Phase 5 plan: Juice.Observability on Juice.Notifications, in-process

**Status:** accepted by the owner, 25 November 2026, with all the recommendations in §2. It follows decision 21 (24 Nov 2026,
`design.md` §19): Observability embeds this service as a library in its own host (D3), and never needs the centralized service; the
Observability architecture foundation records the same as ADR-019. It builds on `design.md` (§4.2–4.4 hosting and migration, §17 the
Observability mapping; section numbers like §17 refer to it) and continues `phase-4c-plan.md`: implementation choices go on from I57,
milestones from M43, and each milestone names the build-board items it closes (`p5-01` …).

**Goal:** Observability's alert, escalation and action-request notifications are delivered by Juice.Notifications running inside the
Observability host, on Observability's PostgreSQL, with no new process, broker or service, and `Juice.Observability.Webhooks` is removed.
Existing receivers see no difference beyond what §2 p5-d8 allows. Admins configure delivery from Juice Console.

**Gate:** the proof points (§6), each shown by a named test or browser journey; Observability's notification acceptance tests (its phases
4–8) pass on the new pipeline; the shadow run (§3 I67) shows no unexplained difference from the old pipeline over the agreed soak (p5-d7);
a local-stack demo and an acceptance record.

**Before starting:** phase 4c (M36–M42) is closed. Phase 5 changes the same API library 4c is still changing, and the Console pages it
mounts in Juice Console (M48) are 4c's.

---

## 1. Scope

**In**

- **Embedded hosting** in this repository: a registration that brings the pipeline, not the service (I57). The pipeline is intake, the
  planner with the route and static-address resolvers, workflow, correlations and escalation, the delivery planner, the dispatcher,
  retention and storms. Channels are webhook, email, Slack and Teams. The service is everything else: producer authentication, the tenancy
  middleware, people, the inbox and its hub, RabbitMQ intake and events, and `services/audit`.
- **`INotificationClient`** in `Juice.Notifications.Abstractions` (I58). Its embedded implementation writes the request in the host's
  transaction (I59).
- **Correlation holds** (p5-d3), a generic addition. A producer can hold a correlation's due escalation steps and release them later, which
  is how a silence keeps working.
- **Dry run** for the dispatcher (I67). A delivery is planned and rendered, then recorded as `would_send` and never sent.
- **In Observability:**
  - the producer adapter: transitions, acknowledgements, resolves, escalations and action requests (I64);
  - held notifications under silences (I65);
  - the `Notifications:Pipeline` switch (I67) and the shadow comparison job;
  - the migration tool (I70) and the webhooks alias (I69);
  - the dead-man path (p5-d4, I72);
  - admin pages in Juice Console (p5-d5, I68);
  - after cutover, the history copy (I71) and the removal of `Juice.Observability.Webhooks`.
- **Package flow** (I73). This repository publishes alpha packages that Observability consumes. An Observability release pins the
  notifications version.

**Out**

- **Mirroring** to a central instance (design §4.3), if p5-d2 is accepted. The request shape stays mirror-ready: idempotency keys and
  labels as §4.3 needs them.
- Subscribers, preferences and the inbox inside Observability (design §4.2: embedded mode never has them).
- SQL Server (phase 4b). Observability runs on PostgreSQL only (p5-d1).
- New channels, and changes to what a channel does. Telegram, SMS and push remain possible later as packages; Observability doesn't use them
  today.
- Observability Cloud and Enterprise. Enterprise consumes Platform packages from its own repositories (Observability ADR-018), so nothing in
  this phase is for Enterprise.

---

## 2. Owner decisions

All eight recommendations were accepted on 25 November 2026.

| # | Question | Recommendation | Why |
|---|---|---|---|
| p5-d1 | **Order.** §16 puts 4b (SQL Server) before phase 5, and p4c-d1 puts 4c before both. | **Phase 5 straight after 4c. 4b follows.** | Observability is PostgreSQL only and needs nothing from 4b. The cost is that 4b's dialect seam (claim store, advisory locks) must also cover the embedded registration. That is a refactor under the same concurrency suite, not new behaviour. |
| p5-d2 | **Mirroring in this phase?** §16 lists it under phase 5. | **Later** (a phase 5b when a customer runs a central instance next to Observability). | Nobody runs one today. Mirroring adds an outbox route, central intake auth for Observability, and a dedup proof across two instances. Keeping the request shape mirror-ready (idempotency key, labels, correlation) costs nothing now. |
| p5-d3 | **Silences and escalation.** Today a silence holds an escalation step that falls due, and the step is sent when the silence ends if the alert is still open. Once escalation moves here (§17), Observability can't see the steps. | **Correlation holds:** `HoldAsync(correlation, reason)` and `ReleaseAsync(correlation)`. Steps that fall due during a hold wait for the release and then run in order, if the correlation is still open. Holds are generic, so any producer can use them. Observability holds when a silence starts to cover an open alert and releases when the silence ends. | Keeps D13: suppression decisions stay with Observability, and this service only obeys. A tenant mute can't do it, because a muted recipient is recorded as `muted` and dropped, not held. |
| p5-d4 | **Dead-man path** (Observability ADR-009). If the notification pipeline itself stalls, who says so? | **A small direct sender in Observability**, kept when Webhooks is removed. It sends to one configured endpoint (`Notifications:DeadMan`) through the SSRF-checked client and signer that are already there. It fires on a stalled dispatcher pulse, the backlog age passing a threshold, or a failed dry-run comparison during the soak. It is rate limited, and readiness reports it too. | An alarm about the pipeline can't depend on the pipeline. One endpoint, no routes and no templates keeps the second path small enough to trust. |
| p5-d5 | **Where are the admin pages?** | **Mounted in Juice Console** from `@juice-js/notifications-admin` (4c, I48), under Alerts › Notifications. The menu shows only what embedded mode has: no subscribers, groups, topics, resolvers, display groups or applications. | Decision 21 accepted that admin pages must be reachable from Juice Console. 4c put the pages in a library so another host could mount them. |
| p5-d6 | **Who administers notifications in Observability?** | **Observability's `Admin` role** changes configuration, as it changes webhook endpoints today. `Operator` reads history and retries deliveries. `Viewer` sees nothing of notifications. | The same people who manage endpoints today keep the job, and the embedded host has no roles of its own. |
| p5-d7 | **Soak period and pass mark.** | **7 days on the local stack under the scale harness at 1×**, with its 15-minute failure cycle and 50 rules. It passes with **zero unexplained differences**. A difference counts as explained only if the dry-run report names a rule for it (for example, the new pipeline's digest boundary falls a few seconds later). | Short enough to finish in a phase. Long enough to cover silences starting and ending, every escalation step the harness's policies reach, and retries across the failure cycle. |
| p5-d8 | **What do existing receivers see?** | **The same body and signature** for the alias's major version: a pass-through webhook template renders the old payload. Its `type` stays `alert.firing`, `alert.resolved` or `alert.escalated`, and its `id` is the new delivery id. Slack, Teams and email get the default templates ported from `ChannelFormatter`. | Receivers dedupe on `id` and switch on `type`, so changing either would break them silently. The signing scheme was already ported in phase 1 (§13.1). |

---

## 3. Implementation choices

| # | Choice | Why |
|---|---|---|
| I57 | **Registration**: `AddJuiceNotificationsEmbedded(configuration, embedded => …)` in a new package `Juice.Notifications.Embedded`. It brings the core, `EF.PostgreSQL` and the chosen provider packages. `AddJuiceNotifications` becomes the same core plus the service's parts (authentication, tenancy middleware, people, inbox and hub, RabbitMQ intake and events, `services/audit`, CORS). Nothing the embedded host doesn't ask for is registered. A composition test checks that an embedded container holds no authentication handler, hub, RabbitMQ connection or audit client of this service's. | Today `AddJuiceNotifications` brings everything and fails without audit, a broker or tokens. A host should not have to switch features off one by one. |
| I58 | **Client**: `INotificationClient` (`SendAsync`, `AcknowledgeAsync`, `ResolveAsync`, `CancelAsync`, `HoldAsync`, `ReleaseAsync`, all by correlation key) in Abstractions, with the HTTP producer API's contract (§5.2–5.3): the same validation, idempotency and error codes. The embedded implementation calls intake directly. An HTTP implementation for centralized waits for p5-d2. | Producers code against one contract in both modes (§4.2). |
| I59 | **One transaction**: the host provides an `INotificationTransaction` (its `DbConnection` and current `DbTransaction`). Observability's adapter takes them from `PlatformDbContext`. `NotificationsDbContext` uses that connection and enlists in the transaction, and the commit belongs to the host. With no transaction open, the client refuses (`no_transaction`) rather than committing on its own. | The point of decision 21: a rolled-back transition leaves no request, and a committed one always has its request. |
| I60 | **Schema**: the `notifications` schema in Observability's database. It keeps its own migrations history table (`notifications.__ef_migrations_history`), applied by Observability's migrator after the platform's migrations. It starts empty, and nothing in the platform schema references it. | Either schema can be migrated, rolled back or dropped (§4.4 step 5) without touching the other. |
| I61 | **Tenancy**: a fixed embedded tenant, Observability's platform tenant id (`PlatformOptions`). `ITenantAccess` comes from the host: Observability's adapter maps the roles in p5-d6. There is no tenancy middleware and no tenant gate. The admin API still takes the tenant from the path and checks it. | Observability has one tenant per deployment. The admin pages already use `/tenants/{id}/…` (p4c-d2), so they work unchanged. |
| I62 | **Audit**: `INotificationsAuditSink`. The service's sink sends to `services/audit` as today. Observability's adapter writes its own `AuditRecord`s in the same transaction. | One audit trail per product, and no audit service in Strict On-prem. |
| I63 | **Application and types**: one application, `observability`, and the types in §17, declared through configuration provisioning (`ManagedBy = config`) at start. There is no producer authentication, because the caller is the host itself. | Types are versioned and validated as any producer's are, so the migration to centralized later (§4.4) finds them already declared. |
| I64 | **Producer adapter** in Observability, replacing `NotificationPlan.Plan` when the pipeline is `new` or `shadow`. `PlanNotificationsHandler` calls `SendAsync` in its own transaction, the one that sets `NotificationsPlannedAt`. The request is:<br>• type `observability.alert.firing` or `.resolved`, with idempotency key `transition:{id}` and correlation `alert:{id}`;<br>• labels `rule`, `severity`, `environment`, `subject`, `event`;<br>• data: today's payload, minus its delivery id.<br>A resolve calls `ResolveAsync` too, and an acknowledgement calls `AcknowledgeAsync`. Action requests become `observability.action.request.*` with correlation `action:{id}` and idempotency key `action:{id}:{event}`. `Actions:NotifyEndpoints` becomes a route on those types. | The outbox already hands each transition over at least once, and the planned-at token makes it exactly once. Sending inside that transaction keeps the guarantee. |
| I65 | **Silences** stay in Observability (D13). A transition covered by a silence is not sent. It is kept in a new Observability table, `notification_holds` (the request and the silence id). The worker's release pass uses the same `HeldNotification.Decide` as today and then sends or drops. An open alert newly covered by a silence gets `HoldAsync(alert:{id})`, and its release gets `ReleaseAsync` (p5-d3). | The same decisions, made by the same tested code. Only what happens after them changes. |
| I66 | **Mapping**, as §17:<br>• an endpoint becomes an integration (webhook, Slack, Teams or email), a target and a route;<br>• the route matches `type` from `Events`, `rule in(…)` from `RuleKeys`, and `environment in(…)`;<br>• `MinimumSeverity` becomes `severity in(…)`, the levels at or above it (`Info`, `Warning`, `Critical`);<br>• `GroupWindowSeconds` becomes `digestSeconds`;<br>• email `Recipients` become external recipients on the route's target;<br>• an escalation policy's steps name the migrated routes;<br>• allowlist entries become `destination_allowlist` rows. | Lossless (§17), and proven both ways by proof point 5. |
| I67 | **Pipeline switch**: `Notifications:Pipeline` = `legacy` (today), `shadow` (legacy sends, and the new pipeline runs with dispatcher `DryRun`), or `new`. In dry run, each delivery runs to the provider call and stops there, recording `would_send` with its rendered body. A comparison job (`ShadowComparer`) matches each transition's legacy deliveries against the new pipeline's, by endpoint and event and by body modulo ids and times. Its output is a metric (`juice.observability.notifications.shadow.differences`), a report endpoint and the dead-man signal (p5-d4). | The cutover in §17 needs a dry run. A comparison per transition finds the case that differs, not just a count. |
| I68 | **Admin API**: `MapJuiceNotificationsAdmin(prefix)` maps the tenant-admin endpoints under the host's own auth (Observability: `/api/v1/tenants/{id}/notifications/…`). `GET …/access` gains `mode: embedded` and the list of pages the mode has, which the library's menu follows. Juice Console mounts the library with `provideNotificationsAdmin({ apiBase, signedIn })`. | The pages, API and checks from 4c, reused. Only the base path and the auth differ. |
| I69 | **Webhooks alias**: `/api/v1/tenants/{id}/webhooks` keeps its shape for one major version:<br>• each endpoint is an integration, target and route triple (`ManagedBy = webhooks-alias`);<br>• deliveries are read from delivery history;<br>• each answer carries `Deprecation` and `Link` headers naming the new endpoints.<br>Endpoints declared in configuration (`Webhooks:Endpoints`) keep loading through the alias until the next major. | §17 step 3. Scripts and configuration that manage endpoints keep working through the cutover. |
| I70 | **Migration tool**: a platform-admin command (`POST …/notifications/migrate`, and the same from the CLI). It runs as a dry-run report first, then applies. It is idempotent and keyed by endpoint key, so a re-run changes nothing. Secret references are kept: `JUICE_WEBHOOK_` becomes `env:` and `ApiSecretDirectory` becomes `file:`. | §4.4 step 1. No secret value is ever read or copied. |
| I71 | **History copy** after cutover: `WebhookDelivery` and `WebhookAttempt` become deliveries, items and attempts with their original ids, resumable and skipping rows already copied (§4.4 step 3). `Juice.Observability.Webhooks` is removed only after it completes. | Delivery history from before the cutover stays readable in the same pages. |
| I72 | **Dead-man** (p5-d4): `DeadManSender` in Observability, using the existing `DestinationPolicy`, SSRF client and `WebhookSigner`, moved into `Juice.Observability.Health`. It reads the dispatcher pulse, the backlog age and the shadow report. It sends at most once per 15 minutes per cause, with a resolve when the cause clears. | The code it needs is already proven, and keeping it is cheaper than writing a new sender. |
| I73 | **Packages**: this repository publishes `-alpha` packages per milestone, following the "release in batches" rule (no stable release per fix). Observability moves to this repository's Juice versions (10.13.1 or later, and `Juice.MultiTenant.AspNetCore` 10.15 only if the core still needs it after I61) in a milestone of its own before M45. An Observability release names the notifications version it carries. | Decision 21's accepted cost: the notifications version travels with Observability's releases. |
| I74 | **Tests**: embedded hosting gets its own integration suite (`EmbeddedHostTests`), run on a minimal host with its own `DbContext`, so it doesn't depend on Observability. On the Observability side, its existing notification tests run against `legacy` and `new` through the switch until legacy is removed. | Both modes stay tested in this repository (decision 21's accepted cost), and Observability proves its own behaviour unchanged. |

---

## 4. What changes in Observability

| Today | Phase 5 |
|---|---|
| `NotificationPlan.Plan` adds `WebhookDelivery` rows | `SendAsync` in the same transaction (I64) |
| `WebhookDispatcher` | this service's dispatcher, in-process |
| `NotificationWorker.ReleaseAsync` flips `Suppressed` to `Pending` | sends or drops from `notification_holds` (I65) |
| `NotificationWorker.EscalateAsync`, `AlertEscalation` | this service's escalation on `alert:{id}`, held during silences (p5-d3) |
| `ActionRequestNotices`, `Actions:NotifyEndpoints` | `observability.action.request.*` types and a route (I64) |
| `ChannelFormatter` | default templates, editable in the Console |
| `/api/v1/tenants/{id}/webhooks`, Console webhook pages | alias (I69), notifications pages in Juice Console (I68) |
| `Webhooks:*` settings | `Notifications:*`, plus the alias reading `Webhooks:Endpoints` until the next major |
| `Juice.Observability.Webhooks` | removed after the history copy (I71). `DestinationPolicy`, the SSRF client and the signer move to Health for the dead-man (I72) |

---

## 5. Milestones

Each milestone ends with its tests, a commit and a build-board update. The review loop runs per milestone (code review after each, two
automatic fix rounds, a third round that confirms), unless the owner says otherwise. Milestones M43–M44 are in this repository; M45–M50 are
mostly in Juice.Observability.

- **M43 Embedded core** (`p5-01`, `p5-02`, `p5-03`): I57–I63. `Juice.Notifications.Embedded`, `INotificationClient` and its embedded
  implementation, the shared transaction, the audit sink, host tenancy, schema and migrations history. `EmbeddedHostTests`: a rolled-back
  host transaction leaves no request; a committed one is delivered after a crash; a duplicate key creates no work; the composition test.
  Alpha packages published.
  - *As built (25 Nov 2026, uncommitted):* **Abstractions**: `INotificationClient` (send, acknowledge, resolve, cancel; holds are M44),
    `NotificationToSend` and its recipient and actor, `NotificationAccepted`, `NotificationRefusedException` (the HTTP API's code,
    sentence and field errors), `INotificationTransaction` (the host's connection and transaction, and `OnCommitted`), `ErrorCodes.NoTransaction`,
    `INotificationsAuditSink` and `NotificationsDataChange`. **Core**: `AddNotificationsPipeline` (Juice.Notifications.Hosting) is the
    pipeline both modes run: the database, the mediator and transaction behavior, the outbox's local route (its messaging packages moved
    from the Api), intake and its reads, provisioning, the stages, storms, retention and the backlog monitor; its `People` switch leaves out
    the local, topic, identity and contact-point resolvers (embedded: routes and addresses only). Contact encryption and the inbox
    integrations stay registered: the stages take them, and they do nothing until used (keys read on first use, the inbox set up only for
    an inbox recipient). `AddJuiceNotifications` is the pipeline plus the service's parts, as before (the shutdown grace setting is the host's).
    `NotificationsDatabase.MigrateAsync` for a host that migrates after its own schema; `Database:Migrate` as before. **Shared transaction**:
    Juice's transaction behavior, seeing a transaction open, only runs the handler; so the client runs each call in its own scope whose
    `NotificationsDbContext` is on the host's connection (`NotificationsDbContext.Configure` gains a `DbConnection` overload) and enlisted
    in its transaction, then saves, dispatches the audit events and saves the outbox itself, and never commits. `CorrelationLifecycle` joins
    an open transaction instead of opening its own. The planner is woken through `OnCommitted` (a host that can't tell leaves it to the
    poll). A duplicate key racing in another transaction fails the host's save on the key (PostgreSQL aborts the transaction), and the
    host's retry gets the original. **Package** `Juice.Notifications.Embedded`: `AddJuiceNotificationsEmbedded(configuration, o => …)`
    (connection string, tenant id, application key and name, types), checked at start; the application provisioned with a client id no
    token carries (`urn:juice-notifications:embedded:{key}`), linked to the tenant, its types declared, after the migrator; the claim
    store; the audit forwarder (Juice's `AuditEvent`s of this service's rows only, by assembly, with the row's own tenant and the
    provisioning actor) to the host's sink when it has one. **Tests** `EmbeddedHostTests` (7): a rolled-back host transaction leaves no
    request (nor the host's row); a committed one is delivered by a second host after the first stopped before planning it; the same key
    twice is one request and wakes nothing; no transaction is refused (`no_transaction`), and a person recipient refused at intake; a
    correlation resolved inside a rolled-back transaction stays open, then acknowledged and resolved; the application, link and type
    provisioned once across restarts, and the provisioning file's changes heard by the sink with tenant and actor (not the host's own
    rows); the composition test (no authentication, SignalR, RabbitMQ, Juice.Audit, Juice.MultiTenant, Api, Messaging or people types).
    Unit 887, integration 381 pass; the service image passes signin, configure, deliveries, why-not and correlations. **Not yet**: the alpha
    packages (published from a `release/**` push).
  - *Review (26 Nov 2026), four rounds:* round 1, 4 findings fixed: the client dispatched the audit events again after its save, which had
    already dispatched them (the context isn't managed: removed); the application's provisioner started after the stages, so on a first
    start a stage could poll before the types existed (`NotificationsPipelineOptions.BeforeStages`: after the migrator and the provisioning
    file, before the stages); a renamed application kept its old name (updated at start); the audit test now checks each change is heard
    once. Round 2, 1 finding fixed: the composition test read only the registrations' type names, so a factory registration would pass it;
    it now also builds the container and checks the service's parts don't resolve. Round 3: the `People` switch's comment said a person is
    refused as an unknown kind; intake says no resolver handles the kind, and a people resolver can't be configured (none installed).
    Round 4 (confirmation): nothing found. Unit 887, integration 381 pass; the service image passes signin and deliveries.
- **M44 Holds, dry run and admin mapping** (`p5-04`, `p5-05`): correlation holds (p5-d3) with their API and the escalation suite extended;
  dispatcher `DryRun` with `would_send`; `MapJuiceNotificationsAdmin`; `GET …/access` reports the mode; the library's menu follows it.
- **M45 Observability on the new pipeline, shadow** (`p5-06`, `p5-07`, `p5-08`): the Juice version move (I73), the embedded registration
  in the host, types (I63), the producer adapter (I64), held notifications (I65), `Notifications:Pipeline` with `legacy` as default.
  Observability's notification tests pass against `new` on the local stack.
- **M46 Migration and alias** (`p5-09`, `p5-10`): the migration tool (I70) with the mapping (I66), the webhooks alias (I69), the ported
  default templates (p5-d8). Proof points 5 and 7.
- **M47 Shadow comparison and soak** (`p5-11`): `ShadowComparer`, its report and metric. Then the soak (p5-d7) starts on the local stack in
  `shadow`. It runs while M48 and M49 are built.
- **M48 Admin pages in Juice Console** (`p5-12`): the library mounted under Alerts › Notifications (p5-d5, I68). The Console's webhook
  pages point to it. Journeys: the 4c journeys `deliveries.mjs`, `configure.mjs` and `secrets.mjs` against Observability's image, plus
  `no-access.mjs` as a Viewer.
- **M49 Dead-man path** (`p5-13`): I72, a drill in `drills.md` (stop the dispatcher, see the dead-man arrive, restart, see it resolve).
- **M50 Cutover and removal** (`p5-14`, `p5-g1` … `p5-g4`): the soak report accepted, `new` as default, the history copy (I71), removal of
  `Juice.Observability.Webhooks`, proof points, demo script, acceptance records in both repositories, `design.md` §16–17 and the
  Observability architecture foundation updated.

---

## 6. Proof points and their tests

| # | Proof point | Test |
|---|---|---|
| 1 | A notification request commits with its alert transition: a rollback leaves none, a crash after commit still delivers, a duplicate creates no work | `EmbeddedHostTests` (rollback, crash, duplicate); Observability's `PlanNotifications` test on `new` |
| 2 | The alert path never waits on delivery: with the dispatcher stopped or every provider failing, transitions keep committing at the harness's 1× rate | Observability scale run with the dispatcher stopped (`scale-tests.md`) |
| 3 | Silences behave as today: a silenced transition is not sent and is released or dropped by the same rules; an escalation step due under a silence waits and runs on release only if the alert is still open | Observability's silence tests on `new`; `CorrelationHoldTests` |
| 4 | Acknowledging stops an escalation whose policy stops on acknowledgement; resolving cancels what is still due | Observability's escalation tests on `new` |
| 5 | Migration is lossless and repeatable: every endpoint, allowlist entry and policy maps across, maps back to the same definition through the alias, and a second run changes nothing | `MigrationTests` (round trip over every field, re-run) |
| 6 | The shadow run matches the old pipeline: zero unexplained differences over the soak | the soak report (p5-d7) |
| 7 | An existing receiver can't tell: the same secret verifies the signature, and the body has the same shape, `type` and a unique `id` | `ReceiverCompatibilityTests` against the sample receiver, old and new |
| 8 | Embedded adds nothing to run: no notifications auth, hub, broker or audit service is registered; the Strict On-prem compose file has no new container | composition test (I57); compose file diff in the acceptance record |
| 9 | Delivery is administered from Juice Console by an Admin, read by an Operator, invisible to a Viewer, and no secret appears | the M48 journeys |
| 10 | The pipeline's own failure is reported without it | the M49 drill |

---

## 7. Risks

| Risk | Mitigation |
|---|---|
| Two `DbContext`s on one connection drift apart: a save in one doesn't see the other's pending changes | The client writes only its own tables and never reads Observability's. I59's tests cover rollback and commit both ways. |
| The service's registration and the embedded one drift: a feature works centralized and breaks embedded | One core both registrations share (I57). `EmbeddedHostTests` run in this repository's CI on every change (I74). |
| Notifications migrations block Observability's start, or the reverse | Separate history tables and ordering (I60). A failed notifications migration fails readiness, not the alert evaluator. |
| The dispatcher competes with Observability's workers for connections and threads | The dispatcher's `MaxParallel` and the stage batch sizes are configured by the host. The 1× scale run (proof point 2) is repeated at 5× before cutover. |
| Webhook receivers break on a subtle body change | Pass-through template and `ReceiverCompatibilityTests` (p5-d8, proof point 7); differences in the shadow report count against the soak. |
| The soak finds a difference late | The comparison runs from M47, while M48–M49 are built, so a difference is found weeks before cutover. |
| Version coupling: a notifications fix needs an Observability release | Alpha packages per milestone; a security or data-loss fix ships at once, as the release rule allows. |

---

## 8. Build board

| Item | Title | Milestone |
|---|---|---|
| p5-01 | `Juice.Notifications.Embedded` registration; core shared with the service; composition test | M43 |
| p5-02 | `INotificationClient` with the embedded implementation; host transaction | M43 |
| p5-03 | Audit sink; host tenancy and access; schema and migrations history | M43 |
| p5-04 | Correlation holds | M44 |
| p5-05 | Dispatcher dry run; `MapJuiceNotificationsAdmin`; access reports the mode | M44 |
| p5-06 | Observability: Juice version move; embedded registration; types | M45 |
| p5-07 | Observability: producer adapter (transitions, acknowledge, resolve, action requests) | M45 |
| p5-08 | Observability: held notifications and holds under silences; pipeline switch | M45 |
| p5-09 | Migration tool and mapping | M46 |
| p5-10 | Webhooks alias; default templates from `ChannelFormatter` | M46 |
| p5-11 | Shadow comparison, report and metric; soak | M47 |
| p5-12 | Admin pages in Juice Console | M48 |
| p5-13 | Dead-man sender and drill | M49 |
| p5-14 | Cutover, history copy, removal of `Juice.Observability.Webhooks` | M50 |
| p5-g1 | Proof points 1–10 green | M50 |
| p5-g2 | Soak report accepted (p5-d7) | M50 |
| p5-g3 | Demo script and acceptance records (both repositories) | M50 |
| p5-g4 | `design.md` §16–17 and the Observability architecture foundation updated | M50 |
