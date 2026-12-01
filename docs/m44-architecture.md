# M44 architecture: holds, dry run and admin mapping

**Milestone:** M44 (`p5-04`, `p5-05`), phase 5. **Base:** `main` = `release/0` = `55342c9` (M43 embedded core).
**Inputs:** `phase-5-plan.md` §2 (p5-d3, p5-d5, p5-d6), §3 (I58, I59, I61, I67, I68), §5 (M43 as built, M44), §6 proof point 3;
`design.md` §4.2–4.3, §5.3, §7.1, §10.2, §11; `deferred.md` #46.
**Status:** architect's design, for the Team Lead and three developers working in parallel worktrees. Open questions are in §11. Where
this document picks a default for one of them, the developers build that default, and it can be changed with a small, contained edit.

---

## 0. What exists today (the facts this design builds on)

| Area | Today (`55342c9`) | Where |
|---|---|---|
| Correlation lifecycle | `CorrelationLifecycle.AcknowledgeAsync / ResolveAsync / CancelAsync`. Each is one transaction: its own, or the host's when one is open (M43). `StopAsync` cancels notifications, recipients, unclaimed deliveries and Running escalations, and bumps each row's `version`, so a worker part way through a step loses its save. | `src/Juice.Notifications/Correlations/Correlations.cs` |
| Correlation row | `correlations` table. Unique `(tenant_id, application_id, key)` (D5). `xmin` row version (`Version`). A request touches the row (`CorrelationBook.ForRequestAsync`), so a request and a resolve can't both commit. | `Juice.Notifications.EF/Entities.cs`, `NotificationsDbContext.cs` |
| Escalation | `escalations`: `Claimable` (`version`, `claimed_by`, `lease_until`, `next_at`), `NextStep`, `State` (Running/Stopped/Exhausted), unique per notification. `EscalationStage` claims a row when it is due. While the correlation is open, the stage hands the step to the planner (notification → `Planning`, `EscalationStep`, `EscalationSpecs`), and the next step is due `AfterMinutes` **after this step ran**. | `Workflows/EscalationStage.cs` |
| Duplicate guard | `notification_recipients` is unique on `(tenant, notification, escalation_step, named_as)` (`Constraints.RecipientNamed`), so a step's names are planned once even if the step runs twice. | `NotificationsDbContext.cs` |
| Claims | `PostgresClaimStore`: one statement, `FOR UPDATE SKIP LOCKED`, `next_at <= now`, no live lease (on the database clock), `version + 1`. A row with `next_at IS NULL` is never claimed. A lost save is `lease_lost`, not a step failure. | `EF.PostgreSQL/PostgresClaimStore.cs`, `Stages/Stages.cs` |
| Embedded client | `EmbeddedNotificationClient`: each call has its own scope. `HostConnection` is set to the host's connection, and the context runs `UseTransactionAsync(host tx)`. The client saves and saves the outbox, and **never commits**. Wake-ups go through `INotificationTransaction.OnCommitted`. With no transaction open, the call is refused with `no_transaction`. | `Juice.Notifications.Embedded/EmbeddedNotificationClient.cs` |
| Dispatcher | `DispatcherStage.SendAsync`. The order is: apply recorded attempts → expiry → correlation closed → tenant gate → provider / integration enabled (or failover) → address, contact point, device, secret → **`provider.SendAsync`** → record the attempt. The rendered body is already on `deliveries.content` (the delivery planner rendered it). | `Delivering/Dispatcher.cs` |
| Admin API | Tenant-admin endpoints live in `Juice.Notifications.Api`, which references `JwtBearer`, `SignalR.StackExchangeRedis`, `Juice.Audit.Api` and `Juice.MultiTenant.AspNetCore`. Access goes through `ITenantAccess` (Juice.MultiTenant.AspNetCore), which offers only `CanAdministerAsync`. `GET /api/v1/access` returns `{ platformAdmin, allTenants, tenants[] }`. | `Api/*.cs`, `Api.Contracts/Access.cs` |
| Composition test | An embedded container has no authentication, SignalR, RabbitMQ, Juice.Audit, Juice.MultiTenant, **Api**, Messaging or people types (it builds the container and resolves them). | `test/…IntegrationTests/EmbeddedHostTests.cs` |
| Console library | `@juice-js/notifications-admin`. `notificationsAdminMenus(basePath, order)` is a static list. The menu comes from `MenuModule.forRoot(...)`. juice-layout's `MenuService.getMenu()` does **not** evaluate `canDisplay` on top-level items (only on lazy-loaded children), and evaluates it synchronously, once. The API base is `apiBase`, and paths are `/api/v1/...`. | `console/projects/juice-js/notifications-admin/src/lib/*` |
| Providers | PostgreSQL only: `Juice.Notifications.EF.PostgreSQL`. **No `EF.SqlServer` project exists** (phase 4b, after phase 5, p5-d1). | `src/` |

Observability's present behaviour, which proof point 3 must keep (`Juice.Observability.Webhooks/NotificationWorker.cs`,
`SilenceMatcher.cs` `EscalationDecision`):
- A due step under a silence is held.
- When the silence ends, the held step is sent if the alert is still open.
- After a late step, the later steps are **spaced**, not sent all at once: "whoever comes later still gets the time the policy gives the
  people before them".

This service already schedules each step relative to when the previous step ran. So a release only has to make the held step due now,
and the rest follows unchanged.

---

## 1. Domain

### 1.1 Aggregates touched

| Aggregate / entity | Change | Invariants (new ones in **bold**) |
|---|---|---|
| **Correlation** (`correlations`) | A hold, orthogonal to `State`: `HeldAt`, `HoldReason`, `HeldBy`. | Unique per (tenant, application, key) (D5). `Version` (xmin) moves on every change. **`HeldAt` is null if and only if `HoldReason` is null (one hold per correlation, not a stack).** **Holding or releasing changes nothing about `State`.** **A hold stands until released: resolve, cancel and reopen leave it as it is (default for §11 Q1).** |
| **Escalation** (`escalations`) | `HeldAt`: when a due step was parked by a hold. | Unique per notification. **A Running escalation with `HeldAt` set has `NextAt = NULL` (never claimed) and keeps its `NextStep`.** **Only a Running escalation is ever parked; Stopped or Exhausted means `HeldAt` is null.** **A held step runs at most once; the existing `RecipientNamed` unique index stays the backstop.** |
| **Delivery** (`deliveries`) | `DryRun`, fixed at planning. New terminal status `WouldSend`. | **`DryRun` never changes after insert.** **A `DryRun` delivery never reaches `provider.SendAsync`, and never has an attempt row.** **`WouldSend` is terminal, is not retryable, and is not a failure (`FailureCheckDue = false`).** |
| Notification, Recipient | None. A released step goes through the planner exactly as an unheld one does. | Unchanged. |

### 1.2 Hold semantics (p5-d3)

- **Hold** (`HoldAsync(key, reason)`):
  - Records the hold on the correlation.
  - From then on, an escalation step of that correlation that falls due is **parked**: it is not run, and it is not dropped.
  - A step already handed to the planner before the hold committed goes on. Holds act at the step boundary. Deliveries already planned
    are not held (Observability holds its own transitions, I65).
  - The fence is in §6.3.
- **Release** (`ReleaseAsync(key)`):
  - Clears the hold.
  - Every parked escalation of the correlation becomes due **now**.
  - Each then runs through the normal `EscalationStage` checks:
    - resolved or cancelled → Stopped;
    - acknowledged and the policy stops on acknowledgement → Stopped;
    - policy deleted → Stopped;
    - otherwise the step runs, and the next step is due `AfterMinutes` after it.
  - So "steps that fell due wait for the release and then run in order, if the correlation is still open" holds. Only one step per
    escalation can be due under a hold, because the next step's timer starts when the previous one runs.
- A hold doesn't affect intake, planning of the original recipients, workflow steps (delay, digest, throttle, condition) or dispatch. It
  affects only escalation steps.
- **No producer events** for hold and release. Unlike acknowledge and resolve, which a tenant admin can also do, only the producer holds
  and releases, so it already knows (§11 Q3, Q9).

### 1.3 State machines

Correlation hold (orthogonal to `Open / Acknowledged / Resolved / Cancelled`):

```mermaid
stateDiagram-v2
    [*] --> Unheld
    Unheld --> Held: HoldAsync(reason) / HeldAt=now, fence running escalations
    Held --> Held: HoldAsync(same reason) / no change
    Held --> Held: HoldAsync(other reason) / reason replaced, HeldAt kept
    Held --> Unheld: ReleaseAsync / clear, parked escalations NextAt=now, fence, wake escalation stage
    Unheld --> Unheld: ReleaseAsync / no change
    note right of Held
      Resolve, cancel and reopen leave the hold as it is (default, §11 Q1).
      Escalations are stopped by resolve or cancel regardless of the hold.
    end note
```

Escalation, with the parked sub-state (`Running ∧ HeldAt ≠ null`):

```mermaid
stateDiagram-v2
    [*] --> Waiting: escalate step starts / NextAt = now + step[0].after
    Waiting --> Parked: due ∧ correlation held / HeldAt=now, NextAt=NULL
    Waiting --> Waiting: due ∧ open ∧ unheld / step handed to planner, NextAt = now + next.after
    Parked --> Waiting: ReleaseAsync / HeldAt=NULL, NextAt=now
    Waiting --> Stopped: resolve / cancel / ack(stop) / policy deleted / notification ended
    Parked --> Stopped: resolve / cancel / ack(stop) (StopAsync and the ack UPDATE stop Running rows)
    Waiting --> Exhausted: past last step
    Stopped --> [*]
    Exhausted --> [*]
```

`Waiting` and `Parked` are both `EscalationState.Running` in the database. **No new `EscalationState` value is added.** The enum is in
Abstractions and is shown by the Console, and a column keeps the change additive.

Delivery: `Pending ──claim──► (DryRun) ──► WouldSend`. `WouldSend` is reached only after every pre-send check the real path makes has
passed. A pre-send check that fails takes the same path as a real run (Failed, Retrying, failover, Expired, Cancelled).

### 1.4 Events

| Event | Kind | Raised by | Notes |
|---|---|---|---|
| none new to producers | — | — | Hold and release raise no `ProducerEvent` (§1.2). |
| Juice `AuditEvent` | domain (EF) | — | Correlations and deliveries aren't `IAuditable`, so nothing new is audited. Admin configuration changes through the embedded admin are audited as today and go to the host's `INotificationsAuditSink` (§6.4). |
| Metrics | telemetry | `EscalationStage`, `CorrelationLifecycle`, `DispatcherStage` | `juice.notifications.escalations.held` (a step parked), `juice.notifications.escalations.released` (parked escalations resumed), and the `would_send` outcome on the existing deliveries metric (or `juice.notifications.deliveries.would_send` if the existing counter has no outcome tag). Recorded through `context.AfterCommit` so a lost save doesn't count. |

---

## 2. Data

All changes go in **one migration**, `HoldsAndDryRun`, in `Juice.Notifications.EF.PostgreSQL/Migrations`, schema `notifications`,
history table `notifications.__ef_migrations_history` (I60). It is landed once, by the shared contract change (§8, M44-0), so the three
worktrees never produce competing model snapshots.

| Table | Column | Type | Notes |
|---|---|---|---|
| `correlations` | `held_at` | `timestamptz NULL` | When the current hold started. |
| `correlations` | `hold_reason` | `varchar(200) NULL` | `TypeRules.IsLabel(reason, 200)`. Observability sends `silence:{id}`. |
| `correlations` | `held_by` | `varchar(200) NULL` | As `acknowledged_by` (`CorrelationLimits.MaxBy`). |
| `escalations` | `held_at` | `timestamptz NULL` | Set when the stage parks a due step; cleared on release. |
| `deliveries` | `dry_run` | `boolean NOT NULL DEFAULT false` | Set by the delivery planner and the digest stage from `Delivery:DryRun`. |

- **Indexes:** none new. Release finds parked escalations through the existing `ix_escalations_correlation (tenant_id, correlation_id)`.
  The claim index on `escalations` already excludes `next_at IS NULL`. Correlations are looked up by the unique key.
- **Optional, not in M44:** a partial index `ix_correlations_held (tenant_id) WHERE held_at IS NOT NULL`, if the Console's correlations
  list gains a "held" filter (§11 Q10).
- **Check constraint:** `ck_correlations_hold CHECK ((held_at IS NULL) = (hold_reason IS NULL))`. This enforces the one-hold invariant.
- **`ModelTests` and `SchemaTests`** must pass: the snapshot matches the model, and the schema is `notifications`.
- **Migration safety:** every column is nullable or has a default. No backfill is needed, and no table is rewritten (PostgreSQL 11+ adds a
  column with a constant default without a rewrite). An embedded host's migrator applies it after its own migrations (I60).
- **SQL Server:** no `Juice.Notifications.EF.SqlServer` project exists, so nothing is needed in M44. **Phase 4b must:**
  - add the same five columns and the check constraint;
  - give the hold and release statements dialect equivalents (`UPDATE … FROM` → `UPDATE … FROM … JOIN`, `ANY({array})` → `IN`/TVP);
  - cover the escalation fence in its concurrency suite.

  Record this in `deferred.md` when M44 closes.

---

## 3. API contracts

### 3.1 Abstractions (`src/Juice.Notifications.Abstractions/Client.cs`)

```csharp
public interface INotificationClient
{
    // … SendAsync, AcknowledgeAsync, ResolveAsync, CancelAsync as today …

    /// <summary>
    /// Holds the correlation's escalation (p5-d3): a step that falls due waits until <see cref="ReleaseAsync"/>, then runs if the correlation
    /// is still open. Again with the same reason is no change; another reason replaces it. Not found: <c>not_found</c>.
    /// </summary>
    Task<CorrelationHold> HoldAsync(string correlationKey, string reason, string? by = null, CancellationToken cancellationToken = default);

    /// <summary>Releases the hold: steps that fell due under it run now, if the correlation is still open. Not held: no change.</summary>
    Task<CorrelationHold> ReleaseAsync(string correlationKey, string? by = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// A correlation's hold after a call: its state, whether it is held (since when, why, by whom), whether the call changed anything, and how
/// many parked escalations a release made due (0 for a hold).
/// </summary>
public sealed record CorrelationHold(CorrelationState State, bool Held, DateTimeOffset? HeldAt, string? Reason, string? HeldBy, bool Changed,
    int Resumed);
```

`ErrorCodes.cs` adds:

```csharp
/// <summary>The caller may read this tenant's notifications but not do this (an admin right it lacks: operate or configure).</summary>
public const string NotAllowed = "not_allowed";
```

The hold endpoints reuse the existing codes: `not_found`, `invalid_request`, `concurrent_change`, `no_transaction`, `not_a_producer`,
`tenant_forbidden`, `tenant_not_linked`.

`Vocabulary.cs` adds a value at the **end** of `DeliveryStatus`. It is stored as a string, so the position doesn't matter to the data:

```csharp
/// <summary>The dispatcher ran in dry run (phase-5-plan I67): every check passed and the rendered body is stored; nothing was sent.</summary>
WouldSend,
```

### 3.2 Core (`src/Juice.Notifications/Correlations/Correlations.cs`)

```csharp
public sealed record CorrelationView(/* … as today … */, DateTimeOffset? HeldAt, string? HoldReason, string? HeldBy);   // appended

public sealed class CorrelationLifecycle(NotificationsDbContext db, TimeProvider clock, IInboxEvents inbox, Events.ProducerEvents events,
    ILogger<CorrelationLifecycle> logger, Stages.StageNudges? nudges = null)   // optional: tests construct it by hand
{
    public Task<Outcome<CorrelationHoldResult>> HoldAsync(Guid tenantId, Guid applicationId, string key, string reason, string? by, CancellationToken ct);
    public Task<Outcome<CorrelationHoldResult>> ReleaseAsync(Guid tenantId, Guid applicationId, string key, string? by, CancellationToken ct);
}

public sealed record CorrelationHoldResult(CorrelationView View, bool Changed, int Resumed);
```

`EscalationStage` reads `correlation.HeldAt` (§6.3).

### 3.3 HTTP: producer API (`Juice.Notifications.Api`, new `CorrelationHoldEndpoints.cs`)

Both endpoints are under the existing group `/api/v1/tenants/{tenantId:guid}/correlations/{key}`:
- the key is decoded by the same raw-target rule as `CorrelationEndpoints.Key`, so a key with a `/` is sent as `%2F`;
- they are always the caller's own application (D5);
- they use `Producers.ResolveAsync(user, ct, forWriting: false)`, so a disabled application may still hold and release;
- **they are producer-only**: no `?application=` for tenant admins (D13, §11 Q3).

| Verb | Route | Body (`Api.Contracts/Correlations.cs`) | 200 | Errors |
|---|---|---|---|---|
| `POST` | `…/correlations/{key}/hold` | `HoldCorrelationBody(string? Reason, string? By)` | `CorrelationResponse` with `heldAt`, `holdReason`, `heldBy` set | 400 `invalid_request` (`/reason` missing, or not a label of 1–200 characters; `/by` as acknowledge); 401 no token; 403 `not_a_producer` (a person's token or an admin's), `tenant_forbidden` (tenancy middleware); 403 `tenant_not_linked` as `Producers` says it; 404 `not_found` (no correlation for this application); 409 `concurrent_change` (a request, resolve or another hold at the same moment; asking again answers on the new state) |
| `POST` | `…/correlations/{key}/release` | `ReleaseCorrelationBody(string? By)` (body optional) | `CorrelationResponse` with the hold fields null | as above, minus `/reason` |

- **Idempotency in the response:** a repeated hold or release answers 200 with the current state. The HTTP response doesn't carry
  `changed` or `resumed`; the client record does. `Idempotency-Key` headers aren't needed, because both operations are idempotent by state.
- **`CorrelationResponse`** gains three fields, appended: `DateTimeOffset? HeldAt, string? HoldReason, string? HeldBy`. The `GET`
  answers carry them too, so the producer's `GET …/correlations/{key}` and the admin's `?application=` read show the hold.
- **`CorrelationListItemResponse`** (`Api.Contracts/Investigate.cs`) gains `DateTimeOffset? HeldAt`, so the Console list can show a
  "held" badge.

### 3.4 HTTP: admin mapping (new package `Juice.Notifications.Admin`)

The package is ASP.NET Core only (`FrameworkReference Microsoft.AspNetCore.App`). It references `Juice.Notifications` and
`Juice.Notifications.Api.Contracts`. **It references no `JwtBearer`, `SignalR`, `Juice.Audit*` or `Juice.MultiTenant*`.**
`Juice.Notifications.Api` references it, and the service maps the same endpoints through it, so the routes don't change in the service.

```csharp
namespace Juice.Notifications.Admin
{
    /// <summary>What a caller may do in a tenant's notifications (p5-d6). Read: pages and history. Operate: retry and replay deliveries.
    /// Configure: every change (integrations, targets, routes, mutes, policies, allowlist, templates, settings, correlation actions).</summary>
    [Flags]
    public enum AdminRights { None = 0, Read = 1, Operate = 2, Configure = 4, All = Read | Operate | Configure }

    /// <summary>Who may administer which tenant's notifications. The service answers from ITenantAccess; an embedded host answers from its own roles.</summary>
    public interface INotificationsAdminAccess
    {
        ValueTask<AdminRights> RightsAsync(ClaimsPrincipal user, Guid tenantId, CancellationToken ct = default);

        /// <summary>The tenants the caller has any right in: every one (Every), or those listed. Agrees with RightsAsync.</summary>
        ValueTask<AdminTenants> TenantsAsync(ClaimsPrincipal user, CancellationToken ct = default);
    }

    public sealed record AdminTenants(bool Every, IReadOnlyList<Guid> Ids);

    /// <summary>For an embedded host (I61): its one tenant; any other tenant is None. The host maps its roles in RightsAsync(user).</summary>
    public abstract class SingleTenantAdminAccess(Guid tenantId) : INotificationsAdminAccess
    {
        protected abstract ValueTask<AdminRights> RightsAsync(ClaimsPrincipal user, CancellationToken ct);
        // RightsAsync(user, id): id == tenantId ? RightsAsync(user) : None. TenantsAsync: [tenantId] when RightsAsync(user) != None.
    }

    /// <summary>
    /// The tenants' display names for the access answer; a missing, empty or blank name is null (0.2.0). Optional: none registered = every
    /// name null. Called once per answer with the distinct tenants the caller has a right in (RightsAsync != None), and not at all when there
    /// are none, under a 2 s deadline. A call that throws or runs past the deadline gives every name null and one warning, never a 500; the
    /// request's own cancellation still cancels. The service registers the tenant directory's names (TenantRecord.Name, so
    /// Tenancy:Tenants:{i}:Name under Configured, none under Open), passed as stored. An embedded host may register its own.
    /// </summary>
    public interface INotificationsTenantNames
    {
        ValueTask<IReadOnlyDictionary<Guid, string?>> NamesAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
    }

    public enum NotificationsMode { Service, Embedded }

    public static class NotificationsAdminRegistration
    {
        /// <summary>The admin endpoints' services (readers, editors, the caller hook). The mode comes from the pipeline (§3.5).</summary>
        public static IServiceCollection AddJuiceNotificationsAdmin(this IServiceCollection services);

        /// <summary>
        /// Maps the tenant-admin API under <paramref name="prefix"/> (e.g. "/notifications"): {prefix}/api/v1/access and
        /// {prefix}/api/v1/tenants/{tenantId}/… for the pages the mode has. Every endpoint needs a signed-in caller (RequireAuthorization()),
        /// and then its right. Returns the group, so a host can add its own policy (.RequireAuthorization("…")). Throws at the call when
        /// no INotificationsAdminAccess is registered.
        /// </summary>
        public static RouteGroupBuilder MapJuiceNotificationsAdmin(this IEndpointRouteBuilder app, string prefix = "");
    }
}
```

**Route shape (default for §11 Q5):** the prefix is a group prefix. Observability maps `MapJuiceNotificationsAdmin("/notifications")`,
which gives `/notifications/api/v1/access` and `/notifications/api/v1/tenants/{id}/deliveries`. Juice Console mounts the library with
`apiBase: '<origin>/notifications'`. The library's paths don't change.

The prefix must start with `/`, have no trailing `/`, and contain no route parameters. Otherwise the call throws.

**Endpoints by mode and right.** Paths are relative to `{prefix}/api/v1/tenants/{tenantId}`. "S" is the service, "E" is embedded.

| Page id (`pages`) | Endpoints | S | E | Right |
|---|---|---|---|---|
| `overview` | `GET /overview` | ✓ | ✓ | Read |
| `deliveries` | `GET /deliveries`, `GET /deliveries/{id}` | ✓ | ✓ | Read (in S, a producer reads its own deliveries, as today, through the caller hook) |
| | `POST /deliveries/{id}/retry`, `POST /deliveries/replay` | ✓ | ✓ | **Operate** |
| `notifications` | `GET /notifications`, `GET /notifications/{id}/recipients` | ✓ | ✓ | Read |
| `correlations` | `GET /correlations`; `GET /correlations/{key}?application=` | ✓ | ✓ | Read |
| | `POST /correlations/{key}/acknowledge, /resolve, /cancel ?application=` | ✓ | ✓ | **Configure** (§11 Q6) |
| `storms` | `GET /storms` | ✓ | ✓ | Read |
| `integrations` | `GET /providers`, `GET /integrations`; `PUT/DELETE /integrations/{key}`, `POST /integrations/{key}/callbacks`, `PUT/DELETE …/targets/{targetKey}` | ✓ | ✓ | Read / Configure |
| `routes` | `GET /routes`; `PUT/DELETE /routes/{key}` | ✓ | ✓ | Read / Configure |
| `mutes` | `GET /mutes`; `POST /mutes`, `DELETE /mutes/{id}` (tenant mutes, moved out of `PeopleEndpoints`) | ✓ | ✓ | Read / Configure |
| `escalation-policies` | `GET`; `PUT/DELETE /escalation-policies/{key}` | ✓ | ✓ | Read / Configure |
| `allowlist` | `GET`; `PUT/DELETE /allowlist` | ✓ | ✓ | Read / Configure |
| `types` | `GET /types`, `/types/{key}`, `/types/{key}/templates/{channel}`, `POST /templates/preview` (a read); `PUT/DELETE …/templates/{channel}` | ✓ | ✓ | Read / Configure |
| `settings` | `GET /settings`; `PUT /settings` | ✓ | ✓ | Read / Configure |
| `display-groups` | display groups, `PUT/DELETE /types/{typeKey}/display-group` | ✓ | — | Read / Configure |
| `subscribers`, `groups`, `topics`, `resolvers` | people endpoints, `/resolver-kinds`, `/resolvers` | ✓ | — | Read / Configure |
| `applications` | `/api/v1/applications…` (platform admin; stays in Api, not in Admin) | ✓ | — | platform role |

A route the mode doesn't have is **not mapped**, so it answers 404. The producer API, `me`, the inbox, the hub, provider callbacks and
applications are never mapped by `MapJuiceNotificationsAdmin`.

**Rights refusals:**
- `RightsAsync == None` → 403 `not_tenant_admin`. This is today's code and sentence.
- Read granted, but not the right the endpoint needs → 403 `not_allowed`.
- **Embedded:** a path `tenantId` other than the embedded tenant → 403 `tenant_forbidden`. This check runs before the host's access, as
  defence in depth (§6.1).

**`GET {prefix}/api/v1/access`** (`Api.Contracts/Access.cs`, additive):

```csharp
public sealed record AccessResponse(bool PlatformAdmin, bool AllTenants, IReadOnlyList<AccessTenantResponse> Tenants,
    string Mode,                       // "service" | "embedded"
    IReadOnlyList<string> Pages);      // the page ids the mode has (table above), in menu order

public sealed record AccessTenantResponse(Guid Id, string? Name,
    IReadOnlyList<string> Rights);     // "read", "operate", "configure"
```

| Mode | `platformAdmin` | `allTenants` / `tenants` | `pages` |
|---|---|---|---|
| Service | as today | as today | all 18 ids (the `applications` page is listed; the existing platform guard still requires `platformAdmin`) |
| Embedded | always `false` | `false` / `[embedded tenant]` when the host grants any right, else `[]` | `overview, deliveries, notifications, correlations, storms, integrations, routes, mutes, escalation-policies, allowlist, types, settings` |

Errors: 401 without a signed-in caller (the host's challenge). There is no 403: a caller with no rights gets `tenants: []`, and the
Console shows its no-access page.

Pages the library has today with no explicit menu id (detail pages such as `deliveries/:id`) belong to their list page's id.

### 3.5 Mode registration (`src/Juice.Notifications/Hosting/Pipeline.cs`)

`AddNotificationsPipeline` registers the singleton `NotificationsHosting(NotificationsMode Mode, Guid? EmbeddedTenantId)`:
- `AddJuiceNotifications` (Api) passes `Service`.
- `AddJuiceNotificationsEmbedded` passes `Embedded` with `options.TenantId`.

`NotificationsMode` is defined in core (`Juice.Notifications.Hosting`) and re-exported for Admin. The host never sets the mode itself,
so the pages can't claim people that the pipeline doesn't have.

### 3.6 Dispatcher dry run (`DeliveryOptions`)

```csharp
/// <summary>
/// Dry run (phase-5-plan I67, Notifications:Pipeline=shadow): deliveries planned while this is true are marked DryRun; the dispatcher takes
/// them through every check to the provider call, then records WouldSend with the rendered body and sends nothing. Read at planning, not at
/// dispatch: a backlog planned dry stays dry after the switch to `new`, so nothing the legacy pipeline already sent goes out twice.
/// </summary>
public bool DryRun { get; set; }
```

It is bound from `{section}:Delivery:DryRun`. Observability sets it from `Notifications:Pipeline` in M45. When it is on, a warning is
logged at start: `Dispatcher in dry run: deliveries are recorded as would-send and not sent`.

The history API's delivery responses already carry `status`. `wouldSend` appears there with no contract change beyond the enum value.
The Console renders it (§8, Dev C).

---

## 4. Rules

### 4.1 Hold validation (Dev A, a pure function, unit-tested)

```text
HoldRules.Decide(state, heldAt, holdReason, newReason) →
  reason invalid           → Invalid(invalid_request, /reason)
  heldAt == null           → Hold (Changed)
  holdReason == newReason  → None
  otherwise                → ReplaceReason (Changed; heldAt and heldBy kept)
ReleaseRules.Decide(heldAt) → heldAt == null ? None : Release (Changed)
```

The correlation state doesn't gate either call (default for §11 Q1). `by` is validated as acknowledge validates it.

### 4.2 Escalation stage, in order (Dev A)

1. `row.State != Running` → done.
2. Policy deleted → Stop `policy-deleted`.
3. Correlation resolved or cancelled → Stop. Acknowledged and `StopOnAcknowledge` → Stop.
4. `NextStep >= steps.Count` → Exhaust. Nothing is sent, so a hold doesn't matter.
5. **New: `correlation.HeldAt is not null` → park:** `row.HeldAt ??= now`, `context.Done(row, null)` (`NextAt = NULL`), log, metric
   `escalations.held` (after commit), return.
6. Notification busy → wait (deferred #46, unchanged).
7. Run the step (unchanged).

The hold is checked after the closed and acknowledged checks, so a held escalation on a resolved correlation is stopped, not parked.

---

## 5. Sequence diagrams

### 5.1 Hold → step due → release while open → step runs (embedded; the service is the same, with its own transaction)

```mermaid
sequenceDiagram
    autonumber
    participant Obs as Observability (host tx)
    participant Cli as EmbeddedNotificationClient
    participant Lc as CorrelationLifecycle
    participant DB as notifications schema
    participant Esc as EscalationStage
    participant Pl as Planner / Dispatcher
    Obs->>Cli: HoldAsync("alert:42", "silence:7") inside tx T1
    Cli->>Lc: HoldAsync (joins T1)
    Lc->>DB: UPDATE correlations SET held_at, hold_reason, held_by (xmin token)
    Lc->>DB: UPDATE escalations SET version+1, claim cleared WHERE corr AND Running (fence)
    Cli-->>Obs: CorrelationHold(Held, Changed)
    Obs->>Obs: COMMIT T1
    Note over Esc: step 2 falls due (next_at <= now)
    Esc->>DB: claim (SKIP LOCKED) and read correlation: held
    Esc->>DB: save escalation held_at=now, next_at=NULL (park)
    Obs->>Cli: ReleaseAsync("alert:42") inside tx T2
    Cli->>Lc: ReleaseAsync (joins T2)
    Lc->>DB: UPDATE correlations clear hold
    Lc->>DB: UPDATE escalations SET next_at=CASE held THEN now, held_at=NULL, version+1, claim cleared WHERE corr AND Running
    Cli->>Obs: transaction.OnCommitted(wake escalation)
    Obs->>Obs: COMMIT T2, then the wake fires
    Esc->>DB: claim, read correlation: Open and unheld
    Esc->>DB: notification Planning, EscalationStep=2; escalation NextStep=3, next_at=now+after(3)
    Pl->>DB: plan step-2 recipients (RecipientNamed unique) and deliveries
    Pl-->>Pl: send
```

### 5.2 Hold → resolve → release → nothing sent

```mermaid
sequenceDiagram
    autonumber
    participant Obs as Producer
    participant Lc as CorrelationLifecycle
    participant DB as notifications schema
    participant Esc as EscalationStage
    Obs->>Lc: HoldAsync(key, reason) and commit
    Esc->>DB: step due, correlation held → park (held_at, next_at NULL)
    Obs->>Lc: ResolveAsync(key) and commit
    Lc->>DB: correlation Resolved; StopAsync: Running escalations (parked included) → Stopped "resolved"
    Note over DB: the hold stays recorded (default §11 Q1)
    Obs->>Lc: ReleaseAsync(key) and commit
    Lc->>DB: clear hold; UPDATE escalations … WHERE Running → 0 rows (Resumed = 0)
    Note over Esc: nothing due, nothing planned, nothing sent
```

Same transaction, either order. Release then resolve, uncommitted, then commit: the stage can't see the uncommitted `next_at = now`, and
`StopAsync` stops the row before commit, so nothing is sent.

Two transactions, release committed first: the stage may run the step before the resolve commits. That is correct, because the
correlation was open and unheld at that moment. The resolve then cancels whatever of the step hasn't been sent yet.

### 5.3 Dry-run dispatch

```mermaid
sequenceDiagram
    autonumber
    participant DP as DeliveryPlanner / DigestStage
    participant DB as deliveries
    participant D as DispatcherStage
    participant P as INotificationProvider
    DP->>DB: INSERT delivery (content rendered, dry_run = DeliveryOptions.DryRun)
    D->>DB: claim
    D->>D: recorded attempts → expiry → correlation closed → tenant gate
    D->>D: provider and integration enabled (else failover or Failed, as real)
    D->>D: address, contact point, device and secret resolved (a failure takes the real path)
    alt row.DryRun
        D->>DB: status=WouldSend, completed_at=now, first_attempt_at ??= now, failure_check_due=false (no attempt row)
        Note over P: never called
    else
        D->>P: SendAsync(...)
        D->>DB: record attempt, apply
    end
```

### 5.4 An embedded host mapping the admin under its own auth

```mermaid
sequenceDiagram
    autonumber
    participant B as Juice Console (browser, bearer)
    participant H as Observability host (auth: JwtBearer, roles)
    participant G as MapJuiceNotificationsAdmin("/notifications")
    participant A as ObservabilityNotificationsAccess : SingleTenantAdminAccess
    participant E as admin endpoint
    participant DB as notifications schema (own connection and tx)
    Note over H: AddJuiceNotificationsEmbedded(...)<br/>AddJuiceNotificationsAdmin()<br/>AddScoped<INotificationsAdminAccess, ObservabilityNotificationsAccess>()<br/>app.MapJuiceNotificationsAdmin("/notifications").RequireAuthorization("read")
    B->>H: GET /notifications/api/v1/access
    H->>H: authenticate (host scheme), authorize (host policy)
    H->>G: access
    G->>A: TenantsAsync(user) and RightsAsync(user, tenant)
    G-->>B: { mode:"embedded", pages:[…], tenants:[{id, rights:["read","operate"]}] }
    B->>H: PUT /notifications/api/v1/tenants/{id}/routes/ops
    H->>G: route group filters
    G->>G: path tenant == embedded tenant? (else 403 tenant_forbidden)
    G->>A: RightsAsync(user, id) includes Configure? (Operator: no → 403 not_allowed)
    G->>E: handler (mediator command, TransactionBehavior)
    E->>DB: own connection string, own transaction, commit (never the host's request tx)
    E-->>B: 200 (JSON with the admin's own serializer options)
```

---

## 6. Cross-cutting rules

### 6.1 Multi-tenant isolation

- **Service, producer hold and release:**
  - The tenancy middleware checks the path tenant against the token.
  - `Producers` resolves the application.
  - The lifecycle finds the correlation by `(tenant, application, key)`, so another application's key, or another tenant's, is 404.
  - **Every SQL statement Dev A writes has `tenant_id = {tenantId}` as its first predicate, and `correlation_id = {id}` from the row read
    under that tenant.**
- **Embedded client:** the tenant is `NotificationsEmbeddedOptions.TenantId`, and the application is `ApplicationKey`. No caller value
  reaches either.
- **Embedded admin:**
  - first, a route-group filter compares the path `tenantId` with `NotificationsHosting.EmbeddedTenantId`, and refuses with 403
    `tenant_forbidden`;
  - then the host's `INotificationsAdminAccess`;
  - then the existing per-tenant queries.
  
  A faulty host access implementation therefore can't open another tenant's rows. There are none in an Observability database, but the
  schema is multi-tenant.
- **Service admin:** `TenantAccessAdminAccess` is an adapter over `ITenantAccess`. `CanAdministerAsync` gives `All`, otherwise `None`.
  `AdministeredAsync` gives `TenantsAsync`. The answers are unchanged from today, so every existing Console and API test holds.

### 6.2 Idempotency

| Case | Outcome |
|---|---|
| Hold twice, same reason | Second is `Changed = false`. No write, so no fence and no xmin move. The service's own transaction is rolled back, as with acknowledge's `Change.None`. |
| Hold twice, different reason | Reason replaced; `held_at` and `held_by` kept; fence again (harmless). |
| Release twice | Second is `Changed = false`, `Resumed = 0`. |
| Hold or release replayed by the host's outbox (at least once) | Same as repeated: idempotent by state, so no key table is needed. |
| Two releases at once (two transactions) | The correlation's xmin lets one commit; the other gets `concurrent_change` (service 409; embedded `NotificationRefusedException(concurrent_change)`, see below). Even with a bug there, `RecipientNamed` plans the step once. |
| Release and resolve at once | xmin serializes them; the loser retries. Either order ends correctly (§5.2). |
| Hold and a new request at once | `ForRequestAsync` touches the correlation (xmin), so one of them retries. |

**Embedded concurrency mapping (Dev A):** the client maps `DbUpdateConcurrencyException` (or `DbConflicts.Classify` → `RowGone`) on any
correlation call to `NotificationRefusedException(ErrorCodes.ConcurrentChange)`.
- A zero-row optimistic update doesn't abort a PostgreSQL transaction, so the host may retry the call in the same transaction.
- A unique violation or serialization failure does abort it (M43's rule). The host retries the whole transaction.

### 6.3 Claim-store fencing (the race analysis)

The escalation row's `version` is the fence (D11). Both hold and release run, after updating the correlation:

```sql
UPDATE notifications.escalations e
SET next_at = CASE WHEN e.held_at IS NOT NULL THEN {now} ELSE e.next_at END,   -- release only; hold leaves next_at
    held_at = NULL,                                                             -- release only
    claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = {now}
WHERE e.tenant_id = {tenantId} AND e.correlation_id = {correlationId} AND e.state = 'Running'
```

For hold, the statement is the same without the `next_at` and `held_at` assignments.

| Race | Without the fence | With it |
|---|---|---|
| **Hold commits while the stage is mid-step** (read "unheld", about to hand the step over) | The step runs after the hold. | The stage's save (escalation and notification, one transaction) finds the version moved, and is `lease_lost`. The row is still due (its `next_at` wasn't changed), is claimed again, sees the hold, and parks. |
| **Release commits while the stage is parking** (read "held", about to save `next_at = NULL`) | The park lands after the release, so the step is **parked forever**. | The park's save is lost. The row keeps its old (past) `next_at`, is claimed again, sees no hold, and runs. |
| Embedded: hold or release uncommitted in the host transaction while the stage tries the row | — | The UPDATE holds row locks until the host commits. The claim uses `SKIP LOCKED`, so the row is skipped. A stage already claimed blocks on its save until the host commits (save lost) or rolls back (save stands, which is correct because the hold never happened). **The host's transaction must stay short.** Document this on `HoldAsync`. |
| Two stage workers | Unchanged: the claim store gives a row to one worker. | — |

- **Wake-up:** a release with `Resumed > 0` wakes `EscalationStage.StageName`.
  - Service: `CorrelationLifecycle`, after its own commit, through `StageNudges`.
  - Embedded: the client, through `transaction.OnCommitted`, never before the commit.
  - A host that can't say when it commits leaves it to the poll.
- **Clocks:** `now` is the application clock (`TimeProvider`), as every `next_at` is. Lease checks stay on the database clock inside the
  claim store. The fence doesn't compare leases; it bumps every Running row of the correlation.

### 6.4 Transaction boundaries

| Path | Transaction |
|---|---|
| Service HTTP hold or release | `CorrelationLifecycle` opens and commits its own (no transaction is open); the wake runs after the commit. |
| Embedded `HoldAsync` / `ReleaseAsync` | `InHostTransactionAsync`: the host's connection and transaction. The lifecycle sees `CurrentTransaction` and joins it; the client saves and saves the outbox; **never commits**. A rollback undoes the hold or release, the fence and the resumption. Without a transaction, `no_transaction`. |
| Escalation stage park or run | The claim is its own short statement; the step's save is its own transaction (StageRunner). |
| Dispatcher dry run | The stage's own save, as any `Finish`. |
| **Embedded admin HTTP** | The request scope's `HostConnection` is empty, so `NotificationsDbContext` connects by the connection string. Juice's `TransactionBehavior` opens and commits its own transaction. **It never enlists in a host transaction the request might also have open.** Audit events go through `AuditForwarder` to the host's sink, inside that transaction. Dev B verifies that `record.User` names the signed-in caller. If Juice's audit reads no user in a host without Juice's HTTP user accessor, an endpoint filter sets `EmbeddedActor.As(caller)` for the request. |

### 6.5 Admin JSON (Dev B)

The service sets global `HttpJsonOptions` (camelCase string enums). **`AddJuiceNotificationsAdmin` must not change the host's global
JSON options**, because Observability's own API would change.

Admin responses are written through an endpoint filter that re-serializes `IValueHttpResult` values with
`NotificationsJson.Options` (web defaults and `JsonStringEnumConverter(CamelCase)`). Request bodies rely on the web defaults
(case-insensitive) that the contracts already need. Vocabulary enums carry `[JsonConverter]`, so they read in any case.

Test this with a host whose global options are PascalCase (§9).

---

## 7. Frontend (`@juice-js/notifications-admin`)

- **Models** (`core/models.ts`):
  - `DeliveryStatus` and `DELIVERY_STATUSES` gain `'wouldSend'`; the badge style is neutral or info, not OK.
  - `CorrelationListItem` and `Correlation` gain `heldAt`, `holdReason`, `heldBy`.
  - `Access` gains `mode: 'service' | 'embedded'`, `pages: string[]`, and `tenants[].rights: ('read'|'operate'|'configure')[]`.
  - An old API without these fields is read as `mode: 'service'` and all pages, so the library works with a 4c-era service.
- **Menu follows the mode:**
  - `notificationsAdminMenus(basePath = '/', order = 1, pages?: readonly string[])` drops items whose id isn't in `pages`, and drops a
    group left empty. With no `pages`, everything stays, so `console/src/app/app-routing.module.ts` is unchanged.
  - Export `NOTIFICATIONS_ADMIN_PAGES: { service: readonly string[]; embedded: readonly string[] }`, which must equal the API's lists.
    Dev B and Dev C share one fixture: a JSON file in the C# test project. A C# test compares it with the API, and the TS constant is
    reviewed against it.
  - Juice Console (M48) calls `notificationsAdminMenus('/notifications', n, NOTIFICATIONS_ADMIN_PAGES.embedded)`.
  - The juice-layout menu is static (`canDisplay` isn't evaluated for top-level items, and is synchronous), so the **runtime** source of
    truth is the access read (below). §11 Q8 covers changing juice-layout.
- **Runtime:**
  - a `pageGuard`, set from each tenant child route's `data: { page: 'subscribers' }`, sends a page outside `access.pages` to `no-access`
    with a new reason `'page'` ("This page isn't part of this deployment's notifications");
  - pages hide links and controls to pages outside `access.pages`: the type page's display-group selector, links to subscribers from
    notification and recipient views, and overview tiles for people.
- **Hold display:** the correlation detail shows "Held since {heldAt} ({holdReason}, by {heldBy})". The correlations list shows a "held"
  badge. Read-only: no hold or release buttons (§11 Q3).
- **Rights in the UI:** not in M44 (§11 Q6). The API refuses with `not_allowed`, and pages already show the API's problem text.
- **Frontend state rules:**
  - `AccessService` keeps an answer per user (5 minutes, or 30 seconds when it grants nothing), so a mode change shows within those limits.
  - The guard and the menu read the same `Access`.
  - No page id comes from the URL into the API path.

---

## 8. Work split

### Landing order

1. **M44-0 "contracts and schema"** (Dev A, first, about half a day; **lands before anything else**). Everyone branches or rebases onto
   it. Contents:
   - `Abstractions/Client.cs`: `HoldAsync`, `ReleaseAsync`, `CorrelationHold`;
   - `ErrorCodes.cs`: `NotAllowed`;
   - `Vocabulary.cs`: `DeliveryStatus.WouldSend`;
   - `Api.Contracts/Correlations.cs`: `HoldCorrelationBody`, `ReleaseCorrelationBody`, the `CorrelationResponse` fields;
   - `Api.Contracts/Investigate.cs`: `CorrelationListItemResponse.HeldAt`;
   - `Api.Contracts/Access.cs`: `Mode`, `Pages`, `Rights`;
   - `EF/Entities.cs` and `NotificationsDbContext.cs`: the five columns and the check constraint;
   - the migration `HoldsAndDryRun` and the snapshot;
   - `CorrelationView` and `ToResponse` populated;
   - `EmbeddedNotificationClient` with `HoldAsync` and `ReleaseAsync` stubs (`NotSupportedException`);
   - an empty `Api/CorrelationHoldEndpoints.cs` with `MapCorrelationHoldEndpoints`, and its call added in `Api/Hosting.cs`;
   - `AccessEndpoints` filling `Mode = "service"`, the full `Pages` and all `Rights`, so it compiles and the service stays green.

   Definition of done: builds; unit and integration tests green; `ModelTests` and `SchemaTests` green.
2. Then **A, B and C in parallel.** **Merge B first** (structural move), then A and C in either order, each rebased on B.

### Dev A: correlation holds (`p5-04`)

- **Scope:**
  - the hold and release rules (§4.1);
  - `CorrelationLifecycle.HoldAsync` and `ReleaseAsync` with the fence (§6.3) and the wake;
  - parking in `EscalationStage` (§4.2);
  - the embedded client's implementation, its OnCommitted wake and the `concurrent_change` mapping (§6.2);
  - the producer HTTP endpoints (§3.3);
  - the held field in the correlations list read;
  - the metrics `escalations.held` and `escalations.released`;
  - `CorrelationHoldTests` (proof point 3) and the escalation suite extended.
- **Owns:**
  - all M44-0 files (until M44-0 lands);
  - `src/Juice.Notifications/Correlations/Correlations.cs`;
  - `src/Juice.Notifications/Workflows/EscalationStage.cs`;
  - `src/Juice.Notifications/History/Investigation.cs` (held in the list only);
  - `src/Juice.Notifications.Embedded/EmbeddedNotificationClient.cs`;
  - `src/Juice.Notifications.Api/CorrelationHoldEndpoints.cs`;
  - tests `CorrelationHoldTests.cs`, `CorrelationHoldApiTests.cs`, `EscalationTests.cs`, `EmbeddedHostTests.cs` and
    `Juice.Notifications.Tests/HoldRulesTests.cs`.
- **Must not touch:**
  - every other file in `Juice.Notifications.Api`;
  - `Juice.Notifications.Admin/*`;
  - `Embedded.cs` and `Pipeline.cs`;
  - `Delivering/*`;
  - `console/**`;
  - the migration after M44-0 (a schema change goes back to the Lead, as a new migration agreed by all).
- **Shared (append-only, low risk):** `src/Juice.Notifications/Telemetry.cs`, where Dev C adds too. Add counters at the end of the file,
  in a block commented `// M44 holds`.
- **Depends on:** M44-0 (its own). Rebases on B before merging. `CorrelationHoldEndpoints.cs` uses `ApiResults`, which B moves to Admin
  with `InternalsVisibleTo Juice.Notifications.Api`; the namespace is unchanged, so A's code compiles on either side of B's move.
- **Definition of done:**
  - every §9 test owned by A is green on the local stack;
  - the existing `EscalationTests`, `CorrelationTests`, `CorrelationDigestTests` and `EmbeddedHostTests` are unchanged and green;
  - `HoldAsync` and `ReleaseAsync` XML docs state the short-transaction rule;
  - `deferred.md`: the 4b entry (§2) and, if picked, the §11 Q1 default noted.

### Dev B: `Juice.Notifications.Admin`, `MapJuiceNotificationsAdmin`, access mode (`p5-05`, admin half)

- **Scope:**
  - new project `src/Juice.Notifications.Admin` (in `Juice.Notifications.slnx`; `InternalsVisibleTo` Api and both test projects);
  - `git mv` (namespace unchanged, to keep diffs small) of the tenant-admin endpoints from Api: `ConfigurationEndpoints.cs`,
    `InvestigationEndpoints.cs`, `HistoryEndpoints.cs`, `CorrelationEndpoints.cs`, `AccessEndpoints.cs`, and `ApiResults.cs` without
    `Producers`, which moves to a new `Api/Producers.cs`;
  - tenant mutes extracted from `PeopleEndpoints.cs` into `Admin/MuteEndpoints.cs`;
  - `NotificationsAudit.Caller` moved to `Admin/AdminCaller.cs`, with `Audit.cs` calling it;
  - the caller hook `IAdminFallbackCaller` (Admin, internal): a non-admin's application for the mixed producer-and-admin reads (history
    list and get, correlation `GET` without `?application=`). The service registers a `Producers`-based one; embedded has none, so the
    caller is refused with `not_tenant_admin`;
  - `AdminRights`, `INotificationsAdminAccess`, `SingleTenantAdminAccess`, the rights filter (per the §3.4 table) and the embedded tenant
    filter;
  - `TenantAccessAdminAccess` (in Api) over `ITenantAccess`;
  - `NotificationsHosting` mode registration (§3.5) in `Pipeline.cs`, and its call in `Embedded.cs` and `Api/Hosting.cs`;
  - `MapJuiceNotificationsAdmin` with the prefix rules and the mapping per mode;
  - `AccessEndpoints` with mode, pages and rights;
  - the admin JSON filter (§6.5);
  - the audit actor check (§6.4);
  - `MapJuiceNotifications` calls `MapJuiceNotificationsAdmin("")`, keeping the service's routes.
- **Owns:**
  - `src/Juice.Notifications.Admin/**`;
  - `src/Juice.Notifications.Api/{ApiResults,Producers,ConfigurationEndpoints,InvestigationEndpoints,HistoryEndpoints,CorrelationEndpoints,AccessEndpoints,PeopleEndpoints,TenantAccess,Hosting,Audit}.cs`;
  - `Api/*.csproj`;
  - `src/Juice.Notifications/Hosting/Pipeline.cs`;
  - `src/Juice.Notifications.Embedded/Embedded.cs`;
  - `Juice.Notifications.slnx`, `Directory.Packages.props` (if needed);
  - tests `EmbeddedAdminTests.cs` (new), `AdminAccessTests.cs` (unit, new), `AdminPagesTests.cs` (unit, new), and edits to
    `ConsoleTests.cs` and `HostingTests.cs` only where the access shape is asserted.
- **Must not touch:**
  - `Correlations.cs`, `EscalationStage.cs`, `EmbeddedNotificationClient.cs`, `CorrelationHoldEndpoints.cs`;
  - `Delivering/*`, `DeliveryOptions.cs`;
  - `console/**`;
  - the migration and `Entities.cs`.
- **Merge risk:**
  - `Api/Hosting.cs` (M44-0 adds one line; B rebases onto M44-0 before its first push);
  - `CorrelationEndpoints.cs` (M44-0 edits `ToResponse`; B moves it after M44-0, so git sees a rename with B's edits);
  - `EmbeddedHostTests.cs` is A's. B's composition test for embedded plus admin goes in `EmbeddedAdminTests.cs`.
- **Depends on:** M44-0. Nothing from A or C.
- **Definition of done:**
  - every existing service test is green with **unchanged routes and answers**, the access fields being additive (`ConsoleTests`,
    `InvestigationTests`, `HistoryTests`, `PeopleApiTests`, `CorrelationTests`, `TenancyTests`, `AuditTests`, `CorsTests`);
  - `EmbeddedAdminTests` is green;
  - the M43 composition test is unchanged and green;
  - the service image passes the 4c journeys (`deliveries.mjs`, `configure.mjs`, `correlations.mjs`, `secrets.mjs`, `no-access.mjs`).

### Dev C: dispatcher dry run and the Console library (`p5-05`, the rest)

- **Scope:**
  - `DeliveryOptions.DryRun` and its start warning;
  - `DeliveryPlanner` and `DigestStage` set `DryRun` on insert;
  - in `DispatcherStage`, the `WouldSend` branch just before `provider.SendAsync` (§5.3), with `FailureCheckDue = false`, no attempt row,
    the telemetry outcome `would_send` and no provider latency;
  - `Retention.cs` counts `WouldSend` as finished;
  - a grep for every `DeliveryStatus` switch or list (storms, investigation overview, failure events, history filters), handling
    `WouldSend` explicitly;
  - the Angular changes in §7.
- **Owns:**
  - `src/Juice.Notifications/Providers/DeliveryOptions.cs`;
  - `src/Juice.Notifications/Delivering/{Dispatcher,DeliveryPlanner,DigestStage,FailureEvents}.cs`;
  - `src/Juice.Notifications/Retention/Retention.cs`;
  - `src/Juice.Notifications/Storms/*` (only if a status list needs `WouldSend`);
  - `src/Juice.Notifications/Telemetry.cs` (shared with A, append-only);
  - `console/projects/juice-js/notifications-admin/**`;
  - `console/e2e/*.mjs` (assertions only);
  - tests `DryRunTests.cs` (new) and `DispatcherTests.cs` (only to add cases);
  - an Angular spec for `notificationsAdminMenus` and `pageGuard`, if the library's test runner works; otherwise covered by a journey and
    noted.
- **Must not touch:** `Correlations.cs`, `EscalationStage.cs`, `Juice.Notifications.Api/**`, `Juice.Notifications.Admin/**`,
  `Embedded/*`, the migration and `Entities.cs`.
- **Merge risk:** `Telemetry.cs` (A); `History/Investigation.cs` if the overview needs a status change. A owns that file, so tell A.
- **Depends on:**
  - M44-0 (`WouldSend`, `Delivery.DryRun`, the `Access` shape);
  - B's `pages` lists. The TS constant must match `AdminPagesTests`; agree the two lists from §3.4 on day one.
- **Definition of done:**
  - `DryRunTests` is green;
  - `DispatcherTests`, `DigestTests`, `FailoverTests`, `RetentionTests` and `TelemetryTests` are unchanged and green;
  - the library builds (`ng build notifications-admin`);
  - the Console app builds with an unchanged menu;
  - the 4c journeys pass on the service image;
  - with a hand-built `Access { mode:'embedded' }` stub (dev server), the menu and guards hide people pages.

---

## 9. QA test plan

Integration tests run on the local stack (`LocalStack.Available`; they skip otherwise, as today). Embedded tests use a minimal host with
its own `DbContext` (I74), as `EmbeddedHostTests` does.

### Unit (`test/Juice.Notifications.Tests`)

| Class | Cases |
|---|---|
| `HoldRulesTests` | Hold when unheld → Hold; same reason → None; other reason → ReplaceReason; release unheld → None; reason empty, too long (201), control characters, surrounding spaces → `invalid_request` `/reason`; `by` as acknowledge. |
| `AdminAccessTests` | `SingleTenantAdminAccess`: other tenant → None, `TenantsAsync` empty when None; `TenantAccessAdminAccess` mirrors `ITenantAccess` (platform admin → Every and All; tenant admin → [its tenant] and All; else None). |
| `AdminPagesTests` | Pages per mode equal the shared fixture; every mapped route belongs to a listed page; every mutating route requires Configure, except retry and replay (Operate) and template preview (Read). The routes are read from the mapped endpoint data source, not hand-listed. |
| `VocabularyJsonTests` (or an existing JSON test) | `DeliveryStatus.WouldSend` serializes as `wouldSend` with the API's options and reads back in any case. |

### Integration: holds (Dev A)

| Class | Cases |
|---|---|
| **`CorrelationHoldTests`** (proof point 3; a manual clock and hand-driven runners, as `EscalationTests`) | 1. Hold, then the step's time passes: the runner parks it (`held_at` set, `next_at` null, no step-2 recipients); further passes claim nothing. Release while open: the step runs once, its recipients are numbered as that step, and the next step is due `after` from the release (spaced, not bunched). 2. Hold → resolve → release: nothing planned; escalation Stopped `resolved`; `Resumed = 0`. 3. Hold → acknowledge: with a policy that stops on acknowledgement, release sends nothing (Stopped `acknowledged`); with a policy that doesn't, release runs the step. 4. Hold and release before the step is due: the step runs on its original time, not early. 5. Hold twice (same reason) is no change; another reason replaces it and keeps `held_at`; release twice is no change. 6. Hold across a reopen (default Q1): hold → resolve → a new request reopens → its escalation's step falls due → parked → release → runs. 7. Policy deleted while parked: release → Stopped `policy-deleted`. 8. Isolation: the same key under another application, and under tenant B, isn't held by a hold on tenant A's; hold and release of an unknown key → `not_found`. 9. **Race, hold during the step:** a test decorator on `EscalationStage` pauses after reading the correlation; the hold commits; resume: the save is `lease_lost`; the next pass parks. 10. **Race, release during the park:** pause before the park's save; the release commits; resume: lost; the next pass runs the step once. 11. **Release vs resolve** in two connections at once: one wins and the other gets `concurrent_change`; the final state is consistent with the winner's order, and nothing is sent when resolve was first. 12. **Two releases at once:** one changes and the other is no change or `concurrent_change`; the step is planned once (count of step-2 recipients). |
| `EscalationTests` (extended) | Existing cases unchanged; a correlation that is never held behaves exactly as before (regression); a parked row isn't claimed by `ClaimAsync` (direct claim-store call). |
| `EmbeddedHostTests` (added cases) | Hold in a rolled-back host transaction leaves the correlation unheld and the step runs; release in a committed host transaction wakes the escalation stage through `OnCommitted` (a counting `INotificationTransaction`), and not before the commit; release in a rolled-back transaction leaves the step parked; hold or release without a transaction → `no_transaction`; a conflicting release in the host transaction → `NotificationRefusedException(concurrent_change)` and the host transaction still usable. |
| `CorrelationHoldApiTests` (service, HTTP) | 200 bodies with `heldAt`, `holdReason`, `heldBy`; release clears them; `GET …/correlations/{key}` shows the hold; the list shows `heldAt`; 400 `invalid_request` with pointers; 404 for another application's key; 403 `not_a_producer` for a tenant admin's token (with or without `?application=`) and a person's token; a disabled application may hold and release; a key with `%2F` round-trips; 409 `concurrent_change` under a forced race; tenant B's token on tenant A's path → `tenant_forbidden`. |

### Integration: dry run (Dev C)

| Class | Cases |
|---|---|
| `DryRunTests` | Planned with DryRun: dispatched to `WouldSend`; the fake provider is called 0 times; `content` stored; no `delivery_attempts` row; `completed_at` set; `failure_check_due` false; no `delivery.failed` event. A digest delivery is dry too. An expired request → `Expired` (not would-send). A correlation closed → `Cancelled`. A disabled integration → failover, then `WouldSend` on the next. A missing secret → retried and then failed as real. A tenant that isn't active → held as real. **Cutover safety:** planned dry, option turned off, dispatched → still `WouldSend`; planned not dry, option on at dispatch → sent for real. Retry or replay of a `WouldSend` → `not_retryable` and not in a replay's filter. Retention removes `WouldSend` rows on the normal schedule. A metric with outcome `would_send` once per delivery (a lost save doesn't double it). Service inbox channel dry → no inbox item and no hub message. |

### Integration: admin mapping (Dev B)

| Class | Cases |
|---|---|
| `EmbeddedAdminTests` (a minimal host: a test auth scheme with role claims, `SingleTenantAdminAccess` mapping Admin to All, Operator to Read and Operate, Viewer to None; prefix `/notifications`) | `GET /notifications/api/v1/access` → `mode:"embedded"`, the embedded pages, one tenant with its rights. Viewer → `tenants:[]`, and 403 `not_tenant_admin` on a page. Operator: reads 200, retry 200, `PUT routes` 403 `not_allowed`. Admin: a full configure round trip (integration, target, route, mute, policy, allowlist, template, settings) works end to end, and a request sent through the client is delivered by the configured route. Another tenant id in the path → 403 `tenant_forbidden`, even with an access stub that grants All everywhere. People, display-group, resolver, application, `me`, inbox, producer and callback routes under the prefix → 404. Anonymous → 401. Routes without the prefix → 404 (nothing leaks to the root). A change commits on its own transaction while a host transaction is open and later rolled back (the change stays). The audit sink hears the change with the signed-in user as actor. Global JSON options set to PascalCase in the host: admin answers are still camelCase with camelCase enums. `MapJuiceNotificationsAdmin` without an `INotificationsAdminAccess` throws at start. A bad prefix (`"notifications"`, `"/n/"`, `"/{x}"`) throws. **Composition:** embedded plus admin resolves no `JwtBearerHandler`, `IAuthenticationHandler` of this service, `HubLifetimeManager`, RabbitMQ, Juice.Audit client, Juice.MultiTenant or people types. |
| Service regression (existing) | `ConsoleTests`, `InvestigationTests`, `HistoryTests`, `PeopleApiTests` (mutes moved, same routes), `CorrelationTests`, `TenancyTests`, `AuditTests` (access records still written in the service), `CorsTests`. Access in the service: `mode:"service"`, all pages, all rights for a tenant admin. |

### Frontend (Dev C)

- A spec, or a journey if specs aren't wired, covering:
  - `notificationsAdminMenus` with the embedded pages drops the People and Display-groups items and the emptied group, and keeps order;
  - `pageGuard` sends `subscribers` to `no-access?reason=page` for an embedded access;
  - an old access answer without `mode` is read as service.
- Journeys on the service image:
  - `correlations.mjs` shows the held badge after the test holds through the producer API;
  - `deliveries.mjs` renders `wouldSend` for a dry-run delivery, if the journey stack can run the App with `Delivery:DryRun=true`;
    otherwise a component check.

### Edge cases (owner in brackets)

- A hold on a correlation with no escalation (nothing to park) [A].
- A hold after the last step (escalation Exhausted, nothing to resume) [A].
- A policy edited shorter while parked: release → Exhaust [A].
- A notification busy (deferred #46) when released: it waits as today [A].
- A reason that is a label with Unicode [A].
- Two parked escalations on one correlation (two notifications) are both resumed, `Resumed = 2` [A].
- `DryRun` with failover across integrations of different kinds [C].
- A digest mixing a dry and a non-dry member. It can't happen: one digest is planned under one option value, so assert the flag comes
  from the digest's planning [C].
- An embedded tenant id in a different case or format in the path. The route constraint is `guid`, and the comparison is by `Guid` [B].

---

## 10. Review focus (for the code reviewer)

1. **The escalation fence (§6.3):**
   - Both hold and release bump `version` and clear the claim on **every Running** escalation of the correlation, in the same transaction
     as the correlation change.
   - The stage's park and run saves the escalation **and** the notification in one save, so a lost version loses both.
   - Confirm no path parks without a fresh read of the correlation in the step.
2. **The order of checks in the stage (§4.2):** closed and acknowledged before held; held before busy; exhausted before held.
3. **Tenant predicates:** every new SQL statement starts with `tenant_id = {tenantId}`; no correlation id is taken from input; the
   embedded admin compares the path tenant with the embedded tenant before the host's access runs.
4. **Transactions:**
   - embedded hold and release never commit;
   - the wake runs only `OnCommitted`;
   - the service wakes after the commit;
   - embedded admin requests never use `HostConnection`;
   - `Change.None` paths roll back the lifecycle's own transaction and don't touch the host's.
5. **Idempotency:**
   - a repeated hold with the same reason writes nothing (no xmin move, which would cause needless `concurrent_change` for a concurrent
     request);
   - `Resumed` counts only rows actually moved from parked to due.
6. **The dry-run boundary:**
   - the `WouldSend` branch sits after every pre-send check and immediately before `provider.SendAsync`;
   - it creates no attempt;
   - nothing sets `DryRun` after insert;
   - `RetryDelivery` and `ReplayDeliveries` keep refusing non-`Failed` statuses;
   - every `DeliveryStatus` switch handles `WouldSend` (grep `DeliveryStatus.` and `Ended`/`InFlight`/`finished` arrays).
7. **Rights (§3.4):**
   - every mutating admin route needs Configure, except retry and replay (Operate);
   - no route is mapped in embedded that the mode lacks;
   - `not_tenant_admin` vs `not_allowed` don't reveal which tenants exist;
   - the access answer agrees with the filters (`AdminPagesTests`).
8. **Host side effects of `AddJuiceNotificationsAdmin`:**
   - no global JSON, authentication, authorization-fallback, CORS, problem-details or exception-handler changes;
   - `RequireAuthorization()` on the group, so anonymous access is never possible even if the host's fallback policy allows it.
9. **Security:**
   - the admin assumes bearer auth or the host's antiforgery. A cookie-auth host must add antiforgery for POST, PUT and DELETE (document
     it on `MapJuiceNotificationsAdmin`; Observability uses JwtBearer);
   - secrets never appear in answers (the 4c rule is unchanged by the move);
   - hold reasons are producer text shown in the Console: they are rendered as text, never as HTML.
10. **Frontend:**
    - the guard and the menu agree on `pages`;
    - a stale kept `Access` after a mode change resolves within the keep window;
    - no page reads `pages` before the access read completes (the `homeGuard` and `goGuard` flow);
    - an old API answer (no `mode`) degrades to service.
11. **The move (B):**
    - a pure `git mv` with namespaces unchanged;
    - routes byte-for-byte the same in the service (compare `EndpointDataSource` route patterns before and after in a test);
    - `InternalsVisibleTo` limited to Api and the test assemblies.

---

## 11. Open questions (product and owner decisions; each has the default this design builds)

| # | Question | Recommendation (built as default) | Why / cost of the alternative |
|---|---|---|---|
| Q1 | **Does a hold survive resolve, cancel and reopen?** | **Yes: a hold stands until the producer releases it.** It is allowed in any correlation state. | D13: the producer decides suppression and this service only obeys. Observability releases when the silence ends, whatever the alert state. Today a reopened alert under an active silence is held automatically, and this keeps that without the adapter re-holding on reopen. Alternative (clear on close): the adapter must hold again in the reopening transaction, or a silenced reopen escalates. That is a one-line change in `Correlations.cs` (clear in `Set(... stops: true)`), plus test 6 flipped. |
| Q2 | **Hold on a correlation that doesn't exist yet?** | **404 `not_found`.** The adapter treats it as nothing to hold. | Observability sends no firing for an alert that opened under a silence (I65), so there is no escalation here to hold. Creating an empty correlation on hold would show request-less correlations in the Console. |
| Q3 | **Can tenant admins hold or release from the Console?** | **No: producer-only** (HTTP and client), and the Console shows the hold read-only. | D13. A Console release would undo Observability's silence behind its back. Alternative: `?application=` through `Owners` with the Configure right; the endpoints are ready for it. |
| Q4 | **Hold expiry (`until`) or maximum duration?** | **None in M44.** The Console shows held since, and the metric `escalations.held` lets an alert fire on long holds. | Observability's silences have ends and it releases. An expiry here would be a second silence clock that could disagree. |
| Q5 | **Admin URL shape in Observability.** I68 writes `/api/v1/tenants/{id}/notifications/…`. | **A group prefix: `/notifications/api/v1/tenants/{id}/…`** and `/notifications/api/v1/access`. The library is unchanged: `apiBase = origin + '/notifications'`. | Same routes and tests as the service. The I68 shape needs a path template in the library (`api.service.ts`, `access.service.ts`, `tenant-refusal.interceptor.ts`) and a split access path. That is about a day for Dev C if the owner prefers it. |
| Q6 | **Rights granularity (p5-d6).** Can an Operator acknowledge, resolve or cancel a correlation from the Console? Should M44 hide write controls by rights? | **Correlation actions need Configure (Admin only). The API enforces rights in M44; the UI hides controls by `rights` in M48.** | p5-d6 names only "reads history and retries" for Operator. Resolving cancels pending sends. UI hiding touches about 10 pages; the API's `not_allowed` text is shown meanwhile. |
| Q7 | **Dry run and the destination policy.** The SSRF, allowlist and HTTPS checks run inside `WebhookProvider.SendAsync`, so a dry run doesn't evaluate them. | **Accept for M44.** M47's comparer names such a difference ("blocked by policy in legacy"). | Evaluating them would need a new provider "check" method on every provider, a new mechanism the plan didn't ask for. |
| Q8 | **Menu following the mode at runtime.** juice-layout evaluates `canDisplay` only for lazy children, synchronously. | **M44: a per-mode static menu (`pages` argument) plus a runtime page guard and in-page hiding.** Raise a juice-layout item for an observable `canDisplay` later (alpha first, then master). | A cross-repo change in M44 would put juice-layout's release on the critical path. |
| Q9 | **Producer events for hold and release** (`correlation.held`, `correlation.released`)? | **No.** | Only the producer calls them. Adding event names is a contract change for every consumer. |
| Q10 | **A "held" filter on the Console's correlations list** (and its partial index)? | **Not in M44.** A badge only. | Add it in M48 if Observability's operators ask. The index ships with it. |
| Q11 | **`DryRun` scope in the service.** Should the centralized service allow `Delivery:DryRun` at all, given it would also dry-run inbox items and verification codes? | **Allow it, with the start warning.** It is useful for staging. | Forbidding it in the service is a one-line start check if the owner prefers. |

---

## 12. Files at a glance

| File | M44-0 | A | B | C |
|---|---|---|---|---|
| `Abstractions/Client.cs`, `ErrorCodes.cs`, `Vocabulary.cs` | ✎ | | | |
| `Api.Contracts/Correlations.cs`, `Investigate.cs`, `Access.cs` | ✎ | | | |
| `EF/Entities.cs`, `NotificationsDbContext.cs`, `EF.PostgreSQL/Migrations/*HoldsAndDryRun*` | ✎ | | | |
| `Juice.Notifications/Correlations/Correlations.cs` | ✎ (view) | ✎ | | |
| `Juice.Notifications/Workflows/EscalationStage.cs` | | ✎ | | |
| `Juice.Notifications/History/Investigation.cs` | | ✎ | | |
| `Juice.Notifications/Telemetry.cs` | | ✎ (append) | | ✎ (append) |
| `Juice.Notifications/Hosting/Pipeline.cs` | | | ✎ | |
| `Juice.Notifications/Delivering/*`, `Providers/DeliveryOptions.cs`, `Retention/Retention.cs` | | | | ✎ |
| `Embedded/EmbeddedNotificationClient.cs` | ✎ (stubs) | ✎ | | |
| `Embedded/Embedded.cs` | | | ✎ | |
| `Api/CorrelationHoldEndpoints.cs` | ✎ (empty) | ✎ | | |
| `Api/Hosting.cs` | ✎ (1 line) | | ✎ | |
| `Api/CorrelationEndpoints.cs`, `AccessEndpoints.cs` | ✎ | | ✎ (move) | |
| other `Api/*.cs`, `Juice.Notifications.Admin/**`, `.slnx` | | | ✎ | |
| `console/projects/juice-js/notifications-admin/**`, `console/e2e/*` | | | | ✎ |
| tests | | `CorrelationHold*`, `HoldRules*`, `EscalationTests`, `EmbeddedHostTests` | `EmbeddedAdminTests`, `AdminAccessTests`, `AdminPagesTests` | `DryRunTests`, `DispatcherTests` (add only), Angular spec |
