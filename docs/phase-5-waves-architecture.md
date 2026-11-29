# Phase 5 delivery architecture: dependency graph, waves, and wave-1 designs (M44–M50)

**Author:** Solution Architect, 26 Nov 2026. **Supersedes** the three-way split in `docs/m44-architecture.md` §8. The rest of that file (the
M44 domain, data, contracts, rules, diagrams, QA and review focus) stays the reference for M44, with the changes listed in §5.1 here.

## Summary

- **The critical path is M44 → M45 → M46 → M47 + the 7-day soak → M50.** M48 and M49 are off it, but both must finish before M50.
- **Wave 1, now:**
  - **Dev A:** M44 in Juice.Notifications (`release/0`).
  - **Dev B:** M45 in Juice.Observability (`release/1.0`).
  - **Dev C:** M46a. That is a small notifications PR (M46-0: the render model gains the delivery id and the escalation) plus the
    Observability mapping, templates and migration-tool core. M46a is not wired into the host.
  - I chose M46 over M49 for Dev C because M46 is on the critical path and M49 isn't.
- **Contracts first:**
  - **M44-0** (Dev A, about half a day) merges to `release/0` before anything else, and its alpha is published by CI. It holds
    `HoldAsync`/`ReleaseAsync`/`CorrelationHold`, `DeliveryStatus.WouldSend`, `DeliveryOptions.DryRun` with a fail-fast guard,
    `ManagedBy.WebhooksAlias`, `INotificationsPipelineHealth` (for M49), the access contract and the schema.
  - **M45-0** (Dev B) moves Observability to Juice 10.13.1, adds the notifications package pins and registers the pipeline in `legacy`.
    It merges to `release/1.0` before M46a.
- **Packages:**
  - Observability consumes **published alphas only**, `0.1.0-alpha.<run>` from GitHub Packages, pinned exactly.
  - Before a merge, use a local feed on the dev box only. It is never committed.
  - One person bumps a pin, in its own one-line commit.
- **Wave 2:** A goes to M48 (Juice Console, which lives in `Juice.Observability/console`); B to M49; C to M46b (alias, wiring, proof
  points 5 and 7).
- **Wave 3:** C on M47 and the soak start. **Wave 4:** M50, by B.
- **Designs found these gaps** in the plan, now open questions:
  - one escalation per notification, whereas Observability starts every matching policy;
  - resolve cancels the resolved notification and a firing still in its group window;
  - absolute vs relative step times;
  - per-endpoint "told" in held decisions;
  - shadow must never send for real, so a guard is added.

---

## 1. Where things live

| Thing | Location | Release branch | Remote |
|---|---|---|---|
| Juice.Notifications | `D:\Workspaces\Juice\services\notifications` | `release/0` (= `main` = `55342c9`) | creatorflow-io/Juice.Notifications |
| Juice.Observability | `D:\Workspaces\Juice\Juice.Observability` | `release/1.0` (`7eab6a6`, clean, no open PRs) | creatorflow-io/Juice.Observability |
| **Juice Console (M48)** | **`D:\Workspaces\Juice\Juice.Observability\console`**: the app is `console/src`, the library is `console/projects/juice-js/observability` (`@juice-js/observability`). `console/README.md` is titled "Juice Console". Its menu is `observabilityMenus()`, which today has `alerts`, `silences` and `notifications` (the webhooks page). | `release/1.0` | same repo as Observability |
| `juice-tenants` | `D:\Workspaces\Juice\juice-tenants`: the tenant admin app. **Not** Juice Console, and not touched in phase 5. | — | — |

Observability code that phase 5 replaces:

| File | What it is |
|---|---|
| `src/Juice.Observability.Webhooks/WebhookDispatcher.cs` | `PlanNotificationsHandler` and `NotificationPlan.Plan` (transition → `WebhookDelivery` rows, held when a silence covers it, `StartEscalations` for every matching policy); `WebhookDispatcher` (send; the SSRF `SocketsHttpHandler` around l.769); `WebhookProvisioner` (`Webhooks:Endpoints`); `AddPlatformWebhooks`. |
| `src/Juice.Observability.Webhooks/NotificationWorker.cs` | `ReleaseAsync` (held → `HeldNotification.Decide` → send or drop, **per alert and endpoint**); `EscalateAsync` (alert row locked, `EscalationDecision.Next`, which is held while silenced). |
| `src/Juice.Observability.Webhooks/SilenceMatcher.cs` | `SilenceMatcher.Find`, `HeldNotification.Decide`, `EscalationDecision.Next/NextAt`. **Step times are absolute from firing**, and spaced after a late step. |
| `src/Juice.Observability.Webhooks/ChannelFormatter.cs` | Slack, Teams and email bodies. |
| `src/Juice.Observability.Webhooks/DestinationPolicy.cs`, `WebhookSigner.cs` | The SSRF policy and the signer (M49 moves them to Health). |
| `src/Juice.Observability.Data/NotificationEntities.cs`, `WebhookEntities.cs` | `Silence`, `EscalationPolicy` (`MinimumSeverity`, `RuleKeys`, `Environments`, `Enabled`, `StopOnAcknowledge`, steps naming `EndpointKeys`), `AlertEscalation`, `WebhookEndpoint`, `WebhookDelivery`, `WebhookAttempt`, `WebhookAllowlistEntry`. |
| `src/Juice.Observability.Agents/ActionRequestNotices.cs`, `ActionApproval.cs` | Action request notices to `Actions:NotifyEndpoints`. |
| `src/Juice.Observability.Api/Endpoints/WebhookEndpoints.cs`, `SilenceEndpoints.cs` | `/api/v1/tenants/{id}/webhooks`; silences, with their held counts. |
| `src/Juice.Observability.Api/PlatformStatus.cs` | `worker_heartbeats`, used for readiness. |
| `src/Juice.Observability.Api/Hosting.cs` | JwtBearer; roles `admin`, `operator`, `viewer`; policies `platform.read` and `platform.operate`. |
| Tests | `test/Juice.Observability.Tests`: `NotificationApiTests`, `NotificationFlowTests`, `NotificationLogicTests`, `WebhookTests`, `WebhookOperationsTests`, `WebhookSecurityTests`. |

**Package facts:**
- Observability is on Juice **10.12.0**. Notifications is on **10.13.1**, plus `Juice.MultiTenant.AspNetCore` 10.15, used only by `.Api`.
- Observability's `nuget.config` already maps `Juice.*` to `nuget.pkg.github.com/creatorflow-io`.
- Notifications' `build.yml` publishes `Juice.Notifications.* 0.1.0-alpha.<run>` (GitHub Packages) and `@juice-js/notifications-admin@alpha`
  (npm) on every push to `release/**` that changes those paths.
- The M43 push ran `alpha-nuget / pack` successfully, so an M43 alpha exists.

---

## 2. Dependency graph

```mermaid
flowchart LR
    M43([M43 embedded core<br/>alpha published]):::done
    M440[M44-0 contracts and schema<br/>notifications]:::contract
    M44[M44 holds · dry run · admin · access · library<br/>notifications]
    M450[M45-0 Juice 10.13.1 · package pins · pipeline in legacy<br/>observability]:::contract
    M45[M45 adapter · holds under silences · switch<br/>observability]
    M460[M46-0 render model: delivery id, escalation<br/>notifications]:::contract
    M46a[M46a mapping · templates · tool core<br/>observability]
    M46b[M46b alias · wiring · proof 5 and 7<br/>observability]
    M47[M47 ShadowComparer · report · metric<br/>observability]
    SOAK{{7-day soak, p5-d7}}
    M48[M48 admin pages in Juice Console<br/>observability console and host]
    M490[M49-0 pipeline health impl<br/>notifications]
    M49[M49 dead-man sender · drill<br/>observability]
    M50[M50 cutover · history copy · removal]

    M43 --> M440 --> M44
    M43 --> M450
    M440 -. hold contract, guard .-> M45
    M450 --> M45
    M44 ==>|DoD: holds work| M45
    M440 -.-> M460
    M450 --> M46a
    M460 -.-> M46a
    M461[M46-1 route digestSeconds<br/>notifications]:::contract
    M460 --> M461
    M461 ==> M46b
    M461 ==> M47
    M46a --> M46b
    M45 ==> M46b
    M44 ==>|DryRun| M47
    M45 ==>|shadow switch| M47
    M46b ==>|config and templates| M47
    M47 --> SOAK --> M50
    M44 ==>|MapJuiceNotificationsAdmin, access, npm alpha| M48
    M45 ==> M48
    M46b -. webhook pages point at alias .-> M48
    M440 -. INotificationsPipelineHealth .-> M490
    M490 --> M49
    M45 ==> M49
    M47 -. shadow-failed cause, stub until then .-> M49
    M48 ==> M50
    M49 ==> M50
    M46b ==> M50

    classDef contract fill:#eef,stroke:#66f;
    classDef done fill:#efe,stroke:#393;
```

Solid thick arrows are **hard** dependencies: they block the start or the definition of done. Dotted arrows are **soft**: a shared
contract landed first, a stub, or an alpha covers them.

| Milestone | Hard (blocks) | Soft (covered by contract, stub or alpha) |
|---|---|---|
| **M44** | M43 (done) | none |
| **M45** | M45-0. **For its DoD:** M44 holds implemented (proof point 3 on `new`) and its alpha | **The hold contract: yes, it can land first.** M44-0 publishes `INotificationClient.HoldAsync/ReleaseAsync` in Abstractions. M45 codes the silence path against it, and its tests needing real holds are marked `[Trait("needs","M44")]` until the M44 alpha lands. `DryRun` (for `shadow`) is the same: M44-0 publishes the option with a **guard that throws if it is true before M44-2 lands**, so `shadow` fails loud and never sends for real. |
| **M46** | M45-0 (package refs, Juice move). **M46b:** M45 merged (types declared, pipeline registered); M46-0 merged | M46a builds and unit-tests the mapping against notifications' public command records (`PutIntegration`, `PutTarget`, `PutRoute`, `PutEscalationPolicy`, `PutAllowlistEntry`) and `ManagedBy.WebhooksAlias` (M44-0). |
| **M47** | M44 (DryRun real), M45 (`shadow`), M46b (migrated config and ported templates; otherwise every body differs) | — |
| **Soak** | M47 merged and deployed on the local stack | It runs while M48, M49 and fixes go on (p5-d7) |
| **M48** | M44 (`Juice.Notifications.Admin`, access mode, npm alpha), M45 (pipeline in host) | M46b, only for pointing the old webhook pages at the new ones. Role mapping (p5-d6) is M48's own `SingleTenantAdminAccess`. |
| **M49** | M45 (a pipeline to watch), M49-0 (the health implementation in notifications) | The `INotificationsPipelineHealth` contract (M44-0) lets the sender, rate limit, readiness and SSRF move be built and tested on a fake. The shadow-failure cause reads an `IShadowReport` stub until M47. |
| **M50** | M47 plus the soak report accepted (p5-g2), M46b (the alias must exist before Webhooks is removed), M48, M49 | — |

---

## 3. Wave plan

Worktrees: `D:\Workspaces\Juice\.worktrees\<repo>-<milestone>`. Notifications PRs target `release/0`; Observability PRs target
`release/1.0`. The lead merges after review and QA (team operating model).

### Wave 1 (start now)

| | Dev A | Dev B | Dev C |
|---|---|---|---|
| Milestone | **M44** (p5-04, p5-05) | **M45** (p5-06, p5-07, p5-08) | **M46a** (part of p5-09, p5-10) |
| Repo, base | notifications `release/0` @ `55342c9` | observability `release/1.0` @ `7eab6a6` | **two worktrees:** notifications `release/0`, after M44-0 merges (for M46-0); observability `release/1.0`, after M45-0 merges |
| Worktree / branch | `.worktrees\notifications-m44`, `feat/m44-*` (one branch per PR) | `.worktrees\observability-m45`, `feat/m45-*` | `.worktrees\notifications-m46-0` (`feat/m46-0-render-model`); `.worktrees\observability-m46`, `feat/m46a-mapping` |
| Lands first | **M44-0**, merged within about half a day, alpha `0.1.0-alpha.N` | **M45-0**, merged within about a day | M46-0 after M44-0; M46a after M45-0 |
| Then | M44-1 holds → M44-2 dry run → M44-3 Admin package → M44-4 library (sequential PRs; each merge publishes an alpha) | adapter, held notifications, silence holds, switch; M45 DoD after the M44-1 alpha | mapping, reverse mapping, step conversion, templates, tool core (report and apply), all unit and integration tested against a notifications schema without the host |

**Collision risks in wave 1:**

- **Notifications repo (A vs C, M46-0):**
  - `Rendering/TemplateRenderer.cs` is C's only.
  - `Delivering/DeliveryPlanner.cs` is shared: A sets `DryRun` on insert, and C passes the delivery id and escalation into the render
    model. The hunks are different, so **C rebases on whichever lands first.**
  - `DigestStage.cs` is the same case.
  - No migration in M46-0.
- **Observability repo (B vs C):**
  - `Directory.Packages.props`: B owns it in M45-0. **Only B bumps notifications pins in wave 1;** C asks.
  - `Juice.Observability.slnx`: both add a project. Trivial; take both lines.
  - **Migrations** (`Juice.Observability.Data/Migrations`, one snapshot): only M45 adds one in wave 1. M46a adds none.
  - Registration: B owns `Juice.Observability.Api/PlatformExtensions.cs` and `WebhookDispatcher.cs`. C adds no registration in M46a.
  - C **reads** `ChannelFormatter.cs`, `WebhookEntities.cs` and `NotificationEntities.cs` and doesn't modify them.
  - New projects: B creates `src/Juice.Observability.Notifications` (adapter). C creates `src/Juice.Observability.Notifications.Migration`.
    No shared files.

### Wave 2 (as each engineer frees up)

| Dev | Next | Base | Needs merged |
|---|---|---|---|
| A (after M44) | **M48**, Juice Console mount plus host admin mapping | observability `release/1.0` | M44 (all), M45 |
| B (after M45) | **M49**, dead-man (plus the **M49-0** notifications PR: `INotificationsPipelineHealth` implementation) | both repos | M45; M44 |
| C (after M46a) | **M46b**, alias, tool wired (endpoint and host command), `MigrationTests`, `ReceiverCompatibilityTests` | observability `release/1.0` | M45, M46-0 |

If M45 isn't merged when A finishes M44, A takes M49 and B takes M48 after M45. Both need M45, so start whichever is unblocked.

**Collision risks in wave 2 (all in Observability):**

| File | M48 | M49 | M46b | Rule |
|---|---|---|---|---|
| `Api/PlatformExtensions.cs`, `Host/Program.cs` | admin mapping | dead-man registration | alias and migrate command | Each milestone adds **one extension method in its own file** and one line here. Merge by taking every line. |
| `Webhooks/WebhookDispatcher.cs` | — | SSRF client extracted (l.~769) | provisioner through the alias (l.~815) | M49 lands its extraction first; M46b wraps `WebhookProvisioner` in a new file rather than editing it. |
| `Webhooks/DestinationPolicy.cs`, `WebhookSigner.cs` | — | moved to Health | M46b may read them for allowlist validation | M49 `git mv`s; M46b references the Health namespace after rebasing. |
| `Api/Endpoints/WebhookEndpoints.cs` | links only | — | alias rewrite | M46b owns it; M48 only changes the console's page. |
| `console/**` | owns | — | — | — |
| `Directory.Packages.props` | npm is in `console/package.json` | notifications pin bump for M49-0 | — | One bump commit at a time, by the lead or the first to need it. |
| Migrations | none | none (dead-man state in memory, §7.3) | none | — |

### Wave 3

- **C:** M47 (ShadowComparer, report, metric), then **start the soak** on the local stack in `shadow`.
- **A and B:** finish M48 and M49, then triage soak differences. A fix to the new pipeline restarts the soak only if it changes what is
  sent (owner's call, Q9).

### Wave 4

- **B:** M50 (cutover, history copy, removal, proof points, demo, acceptance records, `design.md` §16–17).
- **A:** the acceptance record and demo in notifications.
- **C:** the Observability architecture foundation (ADR-019 follow-up).

### Package flow while M44 is unmerged

1. **Published alphas only, in any committed Observability change and in CI.** Pin exact versions in `Directory.Packages.props`
   (`Juice.Notifications.Abstractions`, `.Embedded`, `.Providers.Chat`; later `.Admin`), for example `0.1.0-alpha.123`. Never use
   floating versions. CI needs `GITHUB_PACKAGE_USERNAME` and `GITHUB_PACKAGE_TOKEN`; the source mapping already covers `Juice.*`.
2. **Sequencing:** M44-0 merged → its alpha → M45-0 pins it. Each later M44 PR merged → a new alpha → B bumps the pin when M45 needs it
   (holds: M44-1; dry run: M44-2). The M43 alpha is enough for M45-0 itself.
3. **Before a merge, on the dev box only:**
   - `dotnet pack src -c Release -o D:\Workspaces\Juice\Publish\notifications-local /p:VersionSuffix=dev.<n>`;
   - a user-level `NuGet.Config` source `notifications-local` mapped to `Juice.Notifications.*`;
   - a local edit of the pin.
   - **Never commit it.** The reviewer checks that `nuget.config` and the pins name only GitHub alpha versions.
4. **No `ProjectReference` across repos.** It would break CI and Observability's release pinning (I73).
5. **npm:** `@juice-js/notifications-admin@0.x.y-alpha.<run>`, pinned exactly in `Juice.Observability/console/package.json` (M48).
6. **Versions:** Observability moves to Juice 10.13.1 for every Juice package it uses (I73). `Juice.MultiTenant.AspNetCore` is **not
   added**: Embedded and Admin don't use it (M43 composition test; M44 §3.4 in `m44-architecture.md`).

---

## 4. Cross-milestone contract landed first: M44-0

Dev A lands it as one PR to `release/0`. It merges first and publishes an alpha. On top of `m44-architecture.md` §8 M44-0, it adds:

| Addition | Why, and for whom |
|---|---|
| `INotificationClient.HoldAsync/ReleaseAsync`, `CorrelationHold` (as specified) | M45 silence holds |
| `DeliveryOptions.DryRun`, plus a start guard in `AddNotificationsPipeline`: `if (DryRun && !DryRunSupported) throw new InvalidOperationException("Dry run arrives with M44-2.")`. M44-2 removes the guard. | M45 can build `shadow` safely: an older alpha fails at start instead of really sending beside legacy |
| `ManagedBy.WebhooksAlias = "webhooks-alias"` (`Vocabulary.cs`) and `ErrorCodes.ManagedByAlias = "managed_by_alias"` | M46 rows; API edits of them are refused with `managed_by_alias` (decision G1; Q10 is closed). The commands' `ManagedBy` property and its enforcement are in M46-0. |
| `INotificationsPipelineHealth` (Abstractions): `ValueTask<PipelineHealth> ReadAsync(CancellationToken)`. **Reshaped 26 Nov (M49-0, PR #4), replacing alpha.39's positional record**; see the shape after this table. | M49 builds on a fake; M49-0 implements it |

**`PipelineHealth` contract, as reshaped.** It now uses init properties only, so later additions aren't breaking. The positional
record shipped in alpha.39 is replaced outright; it is an alpha, and M49 is its only consumer.

```csharp
public sealed record PipelineHealth
{
    /// <summary>Whether this host runs the stages (Stages:Run).</summary>
    public bool Running { get; init; }
    /// <summary>Every claimable stage, by its StageName: planner, delivery-planner, digest, escalation, dispatcher.</summary>
    public IReadOnlyDictionary<string, StageHealth> Stages { get; init; } = new Dictionary<string, StageHealth>();
    /// <summary>The largest OldestDue across stages; null when nothing is due anywhere.</summary>
    public TimeSpan? OldestDueAny { get; init; }
}

public sealed record StageHealth
{
    /// <summary>This replica: when a pass last ended (null: none yet, or the stage doesn't run here).</summary>
    public DateTimeOffset? LastPassEndedAt { get; init; }
    /// <summary>This replica: when a step last finished, with any outcome (completed, failed, lease lost). Recorded after each step.</summary>
    public DateTimeOffset? LastProgressAt { get; init; }
    /// <summary>All replicas (database): how long the oldest row has been due and not leased (next_at <= now, lease free); null when none.</summary>
    public TimeSpan? OldestDue { get; init; }
    /// <summary>All replicas (database): rows whose latest step failed (step_failures > 0), counted up to 1000.</summary>
    public int Failing { get; init; }
}
```

- **Queries.** One query per stage table for `OldestDue`, through the existing `ix_<table>_due`. One capped count for `Failing`
  (`SELECT count(*) FROM (SELECT 1 … WHERE step_failures > 0 LIMIT 1000)`), through **a new partial index
  `ix_<table>_failing … WHERE step_failures > 0`** on each claimable table, added by M49-0's migration.
- **The blind spot is closed by `Failing`.** Rows that fail every step back off (their `next_at` moves into the future), so
  `OldestDue` alone can't see them.
- **What isn't measured:** retention, storms and the outbox relay aren't claimable stages.
| `DeliveryStatus.WouldSend`, the access contract, the schema (as specified) | M47, M48 |

---

## 5. Wave-1 designs

### 5.1 M44 (Dev A alone)

Reference: `docs/m44-architecture.md` §0–§7 and §9–§11. It is unchanged except for the following.

- **Work split (replaces §8):** one engineer, five PRs, merged in order:

  | PR | Content | DoD |
  |---|---|---|
  | M44-0 | §4 above | Builds; all tests green; alpha published; M45-0 can pin it |
  | M44-1 | Holds (lifecycle, fence, stage park, client, producer HTTP); `CorrelationHoldTests`, `CorrelationHoldApiTests`, `EscalationTests` and `EmbeddedHostTests` additions | proof point 3's notifications half green |
  | M44-2 | Dry run; guard removed; `DryRunTests` | `WouldSend` end to end |
  | M44-3 | `Juice.Notifications.Admin`, rights, `MapJuiceNotificationsAdmin`, access mode; `EmbeddedAdminTests`, `AdminAccessTests`, `AdminPagesTests`; service regression unchanged | 4c journeys green on the service image |
  | M44-4 | Library: menu `pages`, `pageGuard`, `wouldSend`, held display | library builds, npm alpha published |

- **Merge risk inside the repo:** M44-2 and M46-0 both touch `DeliveryPlanner.cs` and `DigestStage.cs` (§3).
- **Retained defaults:** the M44 open questions Q1–Q11 in `m44-architecture.md` §11 stand. Q1, Q3 and Q5 matter to M45 and M48; see §8
  here.

### 5.2 M45: Observability on the new pipeline, shadow (Dev B)

#### Scope

- I73: the Juice version move.
- The embedded registration, with types (I63).
- The producer adapter (I64).
- Held notifications (I65) and holds under silences (p5-d3).
- `Notifications:Pipeline`: `legacy` (default), `shadow` and `new` (I67).
- Observability's notification tests on `new`.

#### Domain (Observability side)

- **New project `src/Juice.Observability.Notifications`.**
  - It references `Juice.Notifications.Embedded` and `Juice.Notifications.Providers.Chat` (Slack, Teams), plus `Juice.Observability.Data`
    and `Juice.Observability.Webhooks` (for `SilenceMatcher`, `HeldNotification`, `NotificationPlan` constants) until M50.
  - In M50, the shared pure functions (`SilenceMatcher`, `HeldNotification`, `EscalationDecision`) move to `Juice.Observability.Rules`, or
    to a small `Juice.Observability.Silences`, before Webhooks is removed.
- **`NotificationsPipeline` options** (`Notifications:Pipeline` = `legacy | shadow | new`).
  - **legacy:** the pipeline is registered with `Stages:Run=false`. Its migrations run (I60: it starts empty) and nothing is planned or
    sent. The adapter is not called.
  - **shadow:** legacy works as today. The adapter also runs, `Delivery:DryRun=true` is forced (the guard enforces M44-2), and the stages
    run.
  - **new:** legacy planning, dispatch and the worker's release and escalate passes are switched off; the adapter is the only path.
- **`ProducerAdapter`** (I64), called from `PlanNotificationsHandler` in the same `PlatformDbContext` transaction, after
  `NotificationsPlannedAt` is set:
  - **firing:** `SendAsync(type "observability.alert.firing", key "transition:{id}", correlation "alert:{alertId}", labels {rule, severity, environment, subject, event, escalationPolicy?}, data = today's payload minus id)`.
  - **resolved:** `ResolveAsync("alert:{id}")`, then `SendAsync(type "observability.alert.resolved", key "transition:{id}", correlation: none, labels + alert id)`.
    - The resolved request carries **no correlation key**. With one, the resolve would cancel it, and sending it after the resolve would
      reopen the correlation (decision 14). See Q2.
  - **acknowledge** (`AlertEndpoints` acknowledge): `AcknowledgeAsync("alert:{id}", by)` in the same transaction as the ack.
  - **action requests** (`ActionRequestNotices`): `observability.action.request.{pending|approved|rejected|expired|…}`, correlation
    `action:{id}`, key `action:{id}:{event}`, resolved when the request ends.
  - **`escalationPolicy` label:** the adapter computes the matching policy with Observability's own match (severity, rule keys,
    environments, enabled). **The notifications pipeline runs one escalation per notification** (unique `ix_escalations_notification`),
    so when several policies match, see Q1 (default: the migration refuses overlaps, and the adapter picks the first by key and logs).
- **Held notifications (I65)**, new table `notification_holds`. A transition covered by a silence is not sent: it is stored there. The
  worker's release pass (`NotificationsReleasePass`, a leased single-replica worker like `NotificationWorker`) then:
  - finds holds whose silence ended and that no other silence covers;
  - runs `HeldNotification.Decide(event, alert.State, told, acknowledged, stops)`;
  - on Send, calls `SendAsync(stored request)`; otherwise marks the hold dropped (`nothing_to_say_after_silence`).

  **"told"** is per alert here (was a firing request for the alert sent?), not per endpoint as in legacy (Q4).
- **Silence holds (p5-d3)**, new table `alert_holds`:
  - When a silence starts covering an open alert whose firing was sent: `HoldAsync("alert:{id}", "silence:{silenceId}")`, and a row.
  - When no active silence covers it any more: `ReleaseAsync`, and the row is deleted.
  - Each change is one platform transaction (client call plus row).
  - Triggers:
    - **immediately** in `SilenceEndpoints` create, update and cancel (same transaction), so a step falling due right after a silence
      starts is held as legacy holds it;
    - **a pass** every `HoldPassInterval` (15 s) for silences that start or end by time (`StartsAt` in the future, weekly repeats). Q5
      covers the time-based edge.
- **Types (I63)**, declared through `NotificationsEmbeddedOptions.Types`:

  | Type | Correlation | Workflow |
  |---|---|---|
  | `observability.alert.firing` | required | `[{"step":"send"},{"step":"escalate","policyFrom":"labels.escalationPolicy"}]` |
  | `observability.alert.resolved` | optional | send |
  | `observability.action.request.*` | required | send |

  - Each has `externalRecipients` allowed (email recipients).
  - The schemas are today's payload shape.
  - Templates: defaults for now; M46b adds the ported ones.

#### Data (Observability `PlatformDbContext`, one migration `NotificationsAdapter`)

| Table | Columns | Keys and indexes |
|---|---|---|
| `notification_holds` | `tenant_id`, `id`, `alert_id`, `transition_id`, `event`, `silence_id`, `request jsonb` (a `NotificationToSend`), `created_at`, `decided_at NULL`, `outcome NULL` (`sent`, `dropped`) | unique `(tenant_id, transition_id)`; partial index `(tenant_id, silence_id) WHERE decided_at IS NULL` |
| `alert_holds` | `tenant_id`, `alert_id` (pk with tenant), `silence_id`, `held_at` | — |

The notifications schema is migrated by `NotificationsDatabase.MigrateAsync` after the platform's migrations (I60). A failure fails
readiness, not the alert evaluator (risk table, §7 of the plan).

#### Contracts consumed

- `INotificationClient` (all six calls), `INotificationTransaction`, `INotificationsAuditSink`, `NotificationsEmbeddedOptions`,
  `TypeDeclaration`.
- **`INotificationTransaction` adapter:** `Connection = db.Database.GetDbConnection()`; `Transaction = db.Database.CurrentTransaction?.GetDbTransaction()`;
  `OnCommitted` through an EF `DbTransactionInterceptor` on `PlatformDbContext` that runs the registered actions on `TransactionCommitted`
  for that transaction (falls back to `false`, so the request waits for the poll).
- **Audit sink:** writes Observability `AuditRecord`s in the same transaction (I62).

#### Rules

- **Transactions:**
  - Every client call is inside the Observability command's transaction (TransactionBehavior on `PlatformDbContext`). Never call the
    client outside one: it is refused with `no_transaction`.
  - Keep these transactions short, because hold and release lock escalation rows (M44 §6.3).
- **Idempotency:**
  - `transition:{id}` keys plus the `NotificationsPlannedAt` token: an outbox redelivery creates no second request.
  - Hold and release are idempotent by state.
  - `notification_holds` is unique per transition, and its release pass writes `decided_at` in the same transaction as `SendAsync`.
  - **A duplicate key racing in another transaction aborts the PostgreSQL transaction** (M43). The handler's retry finds
    `NotificationsPlannedAt` set and does nothing.
- **Tenancy:** the embedded tenant is the platform tenant id (`PlatformOptions`, "the tenant is its Id", PR #4). The adapter never takes a
  tenant from input.
- **Coexistence (spike, day 1):**
  - The host already registers Juice messaging (`AddMessaging`, the outbox on `PlatformDbContext`, TransactionBehavior).
    `AddNotificationsPipeline` registers the mediator, the outbox and TransactionBehavior for `NotificationsDbContext`. Prove both
    contexts' behaviors and outboxes coexist in one container, and that a `PlatformDbContext` command doesn't open a
    `NotificationsDbContext` transaction or the reverse. **This is M45's biggest technical risk.**
  - **Spike result (Observability PR #5) and decision, 26 Nov.** Two defects:
    - each TransactionBehavior wraps every command;
    - `NotificationsRoutes` answers `local` for *every* message, and Juice's `CompositeMessagePublishingPolicy` concatenates routes
      without de-duplicating, so platform events get two outbox deliveries.

    The host workaround, `Coexistence.Isolate` in `Juice.Observability.Notifications`, **stays for M45-0 and is not blocked on upstream**.
    It is removed in two steps once the upstream fixes reach published packages:

    | Fix | Where, who | What | Removes from `Coexistence` |
    |---|---|---|---|
    | U1 | Juice `release/10` (`core/src/Juice.Messaging/Policies/Internal/DefaultEventPublishingPolicy.cs`), Dev B, a Juice patch (10.13.x) | `CompositeMessagePublishingPolicy` returns distinct routes (`PublishRoute` value equality), with a unit test for two policies giving the same route | `DistinctRoutes` |
    | U2 | Notifications, PR "M44-c coexistence", Dev A, after M44-1 (it blocks nothing) | `NotificationsTransactionBehavior` passes through requests that aren't the pipeline's (owned by an explicit marker interface or an assembly list in `Juice.Notifications.Hosting`, not by name prefix); `NotificationsRoutes` answers only for the pipeline's own message types and returns no route for others (if `PolicyResolveContext` names the source context, scope by that instead); a composition test in notifications with a foreign `DbContext`, its own behavior and policy | `PipelineCommandsOnly`, and the pipeline half of the route fix |

    The **platform half stays in Observability for good**: its own `PlatformTransactionBehavior` should wrap only platform commands. Move
    `PlatformCommandsOnly` into the platform's registration in M45 proper; it is Observability's own rule, not a workaround.

    `EmbeddedCompositionTests` stay as the regression guard through both removals: one platform event gives one outbox delivery and is
    handled once; a platform command opens no notifications transaction, and the reverse; a client call inside a platform command runs
    in the host's transaction only.
  - **Deferred inside M45, both required for M45's DoD:**
    - **A failed notifications migration must fail readiness, not stop the host** (plan §7 risk). Condition: **no Observability release
      or image tag is cut from `release/1.0` until this lands**, because in `legacy` today a notifications migration failure would stop
      Observability.
    - **The audit sink (I62).** Until it lands, only the start-time provisioning of the application and types goes unaudited. It must
      land before M45's DoD and before M48 lets admins edit.
- **Escalation of a firing held under a silence (decision, 26 Nov).**
  - **Legacy behaviour.** `StartEscalations` runs at plan time, silenced or not. A step that falls due under the silence is held, and
    sent at the silence's end. Later steps are then *spaced* from it (`EscalationDecision.NextAt`). So at release legacy sends the held
    firing **and step 1 at once**, if `firedAt + a[0]` has passed, and later steps follow `a[k] − a[k−1]` after. It does not jump to
    later steps.
  - **The new pipeline as built.** The request is sent at release, so its escalation starts then, and step 1 is due `a[0]` *after the
    release*. That pages the first tier up to `a[0]` minutes later than today.
  - **This is not just an explained difference.** It misses proof point 3 ("an escalation step due under a silence … runs on release").
  - **Fix: a request occurrence time.**
    - `NotificationToSend.OccurredAt` (optional; HTTP body `occurredAt`; stored on `requests.occurred_at`; defaults to accepted-at;
      refused when it is in the future, beyond a small clock skew, or more than 7 days old: `invalid_request` `/occurredAt`).
    - The `escalate` workflow step times its **first** step from it: `NextAt = max(now, occurredAt + a[0])`.
    - Later steps stay relative to the previous run, which reproduces legacy's spacing.
    - Nothing else reads it (delay, throttle and digest windows stay on acceptance).
  - **Refinement (26 Nov, M45-n at `7d0a7b6`):**
    - `requests.occurred_at` is stored **only when the producer sent it**: null otherwise, including requests from before the
      migration.
    - With null, the first step keeps today's timing: `a[0]` after the escalation starts. Producers that don't send it see no change.
    - With a value, the first step is due at `max(now, occurredAt + a[0])` **even when a workflow `delay` precedes `escalate`**: the
      producer anchored the escalation clock to the event. A delay longer than `a[0]` makes step 1 due as soon as `escalate` starts.
      Document this on the field.
    - **Never refused (revised 26 Nov, PR #8 review).** Refusing drops the whole notification: a firing held past 7 days (a long
      or `RepeatWeekly` silence), or a producer with a fast clock, would never notify. Instead:
      - any value is accepted and **stored as sent**;
      - the `escalate` step **clamps it where it is used**, to `[now − 7 d, now + 5 min]`;
      - `max(now, …)` already makes an old or future value "due at once" or "on schedule";
      - each clamp counts on `juice.notifications.requests.occurred_at_clamped` (`direction` = `past` / `future`) and logs a warning
        once per request;
      - the adapter doesn't clamp, so there is one rule in one place.
    - Tests:
      - null keeps the old timing, including after a delay;
      - a value with a delay is timed from the event;
      - 30 days old is accepted, and step 1 is due at once (clamp counted);
      - 1 h ahead is accepted, and step 1 is due at `now + 5 min + a[0]` at most (clamp counted);
      - a pre-migration row keeps the old timing.
  - **The adapter** sends `OccurredAt = transition.At` (the firing time) for every firing, held or not.
  - **Owner:** a notifications PR "M45-n occurredAt" by Dev A, after M44-c: Abstractions plus Contracts, a migration
    (`requests.occurred_at`), `IntakeValidationTests`, and an `EscalationTests` case where a late request's first step is due at once.
    M45 pins its alpha. **Required for M45's DoD** (`SilenceHoldTests`: a firing held past `a[0]` gets step 1 at release).
  - Not an owner question: it restores today's behaviour.
- **Action requests whose event ends the request (confirmed).** Their types have **optional** correlation, and the ending notice is sent
  **without** a correlation key, for the same reason as the alert resolved notice (Q2). The adapter calls `ResolveAsync("action:{id}")`
  first (stopping anything still due), then sends the ending notice with the label `action` = the id, so it is still findable. Pending
  and intermediate events carry `action:{id}`.
- **Parallel notification handlers on a shared DbContext (decision).**
  - Juice's mediator runs a mediator notification's handlers in parallel (`RunParallel`) unless the notification is
    `ISequenceNotification`. Two handlers using one scoped `DbContext` or connection hang Npgsql (EF contexts aren't thread-safe).
  - **Observability today:** `AlertTransitioned` has a single handler (`PublishAlertTransitioned`), so the bug is latent, not live.
    **Fix it now in M45** (Dev B, one line plus a test): make `AlertTransitioned` an `ISequenceNotification`, along with any platform
    notification whose handlers touch the scoped context. M45's own events are already sequential.
  - **Embedded host rule:** Juice's EF `AuditEvent`s are dispatched on save and can't be marked. `AuditForwarder` and any host handler
    of `AuditEvent` would run in parallel on the shared connection. So the host's audit sink must not be an `AuditEvent` handler: it is
    called only by the forwarder. Add a composition test: exactly one `AuditEvent` handler that touches a context.
  - **Juice, U3** (Dev B, with U1 in the same 10.13.x patch, not blocking): add an opt-in `MediatorOptions` default publish strategy
    (`Sequential` / `Parallel`). Observability and both notifications hosts set `Sequential`. **Don't change Juice's default** in 10.x:
    it is a behaviour change for every consumer. Recorded as a framework issue.

#### Sequences

```mermaid
sequenceDiagram
    autonumber
    participant OB as Outbox (local route)
    participant H as PlanNotificationsHandler (PlatformDbContext tx)
    participant AD as ProducerAdapter
    participant C as INotificationClient (embedded)
    participant N as notifications schema
    OB->>H: AlertTransitioned(transition)
    H->>H: NotificationsPlannedAt = now (concurrency token)
    alt pipeline = legacy or shadow
        H->>H: NotificationPlan.Plan (legacy rows)
    end
    alt pipeline = shadow or new
        alt a silence covers the transition
            H->>H: notification_holds row (request kept)
        else firing
            H->>AD: firing
            AD->>C: SendAsync(firing, transition:{id}, alert:{id}, escalationPolicy)
            C->>N: request (host tx, not committed)
        else resolved
            AD->>C: ResolveAsync(alert:{id})
            AD->>C: SendAsync(resolved, transition:{id}, no correlation)
        end
    end
    H->>H: COMMIT (both schemas together)
    H-->>C: OnCommitted → planner woken
```

```mermaid
sequenceDiagram
    autonumber
    participant S as SilenceEndpoints / HoldPass (platform tx)
    participant C as INotificationClient
    participant E as EscalationStage (notifications)
    S->>S: silence created, covers open alert 42 (firing sent)
    S->>C: HoldAsync("alert:42", "silence:7")
    S->>S: alert_holds(42, 7) and COMMIT
    E->>E: step due → parked
    S->>S: silence 7 ends, no other covers 42
    S->>C: ReleaseAsync("alert:42")
    S->>S: delete alert_holds(42) and COMMIT
    E->>E: woken → alert open? run step : stop
```

#### Definition of done

- `legacy` is the default, and with it Observability behaves byte-for-byte as before: every existing test is unchanged and green.
- Observability's notification tests (the six classes listed in §1) **run against `legacy` and `new`** through a test switch (I74). Where
  a test asserts `webhook_deliveries` rows, it gets a pipeline-neutral assertion through the sample receiver (`samples/`) or a
  per-pipeline assertion helper.
- Proof points 1, 3 and 4 hold on `new`.
- `shadow` sends nothing new (receiver count unchanged) and records `WouldSend` once the M44-2 alpha is pinned.
- A composition test: no notifications auth, hub, RabbitMQ or audit client in the host (proof point 8).
- The pins name published alphas.

#### QA plan

| Class (`test/Juice.Observability.Tests`) | Cases |
|---|---|
| `NotificationsPipelineSwitchTests` | `legacy` registers no stages and no adapter calls; `shadow` forces DryRun and fails at start on an alpha without dry run; `new` disables `WebhookDispatcher` and the `NotificationWorker` release and escalate passes. |
| `ProducerAdapterTests` | A firing becomes one request with the key, correlation, labels and data (payload minus id); an outbox redelivery is one request; a rolled-back transition leaves no request **and** no transition change; a resolve calls `ResolveAsync`, then sends the resolved request without a correlation; acknowledge in the same transaction; action request events map; a crash after commit is still delivered (second host). |
| `HeldNotificationTests` (new path) | Silenced firing → hold row, no request; silence ends → `Decide` Send → request, `decided_at` set; alert resolved meanwhile → dropped; another silence still covers → stays; a release pass on two replicas → one request (unique key plus lease). |
| `SilenceHoldTests` (proof point 3, with `CorrelationHoldTests` in notifications) | Create silence → `HoldAsync`, row; a due step waits; cancel silence → `ReleaseAsync`, the step runs if the alert is open; resolved while silenced → nothing on release; two overlapping silences → release only after both end; a silence by time (`StartsAt` in the future) is held by the pass within `HoldPassInterval`; a rolled-back silence create leaves the correlation unheld. |
| `EscalationOnNewTests` (proof point 4) | Acknowledge stops a stop-on-ack policy and not the others; resolve cancels what is due; step spacing equals legacy's for an on-time run. |
| `EmbeddedCompositionTests` | The host's container: no `JwtBearerHandler` of notifications, no SignalR hub, no RabbitMQ, no Juice.Audit client; both TransactionBehaviors coexist (a platform command commits only its own context). |
| Existing six suites | `legacy` unchanged; `new` through the switch. |

#### Review focus

1. Every client call is inside the platform transaction, and none runs in a `BackgroundService` without one.
2. The `OnCommitted` interceptor fires only for the matching transaction and never on rollback.
3. The resolved request has no correlation key, and the order of resolve and send within one transaction is right.
4. Hold and release are paired with `alert_holds` atomically; overlapping silences are handled.
5. `shadow` can never really send: the guard, plus a test that a provider is never called in `shadow`.
6. The two TransactionBehaviors and outboxes are isolated.
7. Policy selection (Q1) is logged when it is ambiguous.
8. No tenant comes from input.
9. The pins are published alphas.

### 5.3 M46: migration tool, mapping, alias, templates (Dev C; M46a in wave 1, M46b in wave 2)

#### M46-0 (notifications repo, a small PR after M44-0)

- `RenderModel` gains `Delivery(Guid Id)` and `Escalation(int Step, string Policy)?`, exposed to Scriban as `delivery.id`,
  `escalation.step` and `escalation.policy`.
- `DeliveryPlanner` and `DigestStage` pass them in. The delivery id is generated before rendering; escalation from the recipients'
  `EscalationStep` and the escalation's policy key.
- Add these to the `TemplateRenderer.Check` allowed names.
- **Ownership (decision G1, 26 Nov):**
  - `PutIntegration`, `PutTarget`, `PutRoute`, `PutAllowlistEntry` and `PutEscalationPolicy` gain a public init-only
    `string? ManagedBy { get; init; }`. It is set only by in-process callers (provisioning, the alias, the migration tool).
  - The API endpoints build these commands field by field and never bind or set it. They pass `null`, which means `api`. Add a test
    that a body naming `managedBy` changes nothing.
  - The existing `internal Provisioned` path is re-expressed as `ManagedBy = ManagedBy.Configuration`.
  - Each handler refuses an edit or delete of a row whose `ManagedBy` differs from the caller's:
    - API → alias row: 409 `managed_by_alias`;
    - API → config row: `managed_by_configuration` (unchanged);
    - provisioning → alias row, or alias → api or config row: a conflict outcome, which the migration report shows as `conflict`.
  - `ErrorCodes.ManagedByAlias = "managed_by_alias"` and `ManagedBy.WebhooksAlias` go in **M44-0** (Dev A) if it hasn't merged; if it
    has, in M46-0.
- **Ownership amendment (26 Nov, accepted from dev-c):**
  - `ErrorCodes.ManagedByApi = "managed_by_api"` (409) is the answer when the alias, the migration tool or provisioning tries to change
    or delete a row made through the API. The migration report shows it as `conflict`.
  - The matching `Delete*` commands get the same public init-only `ManagedBy`, under the same rule: never bound or set by the API, and
    covered by `OwnershipTests`.
- **Render cost (decision, 26 Nov):** render **once per channel** for a recipient's destinations, unless the chosen template references
  `delivery`; only then render once per destination.
  - `TemplateRenderer` works out "uses `delivery`" from the syntax tree, where `Check` already walks it, and caches the flag with the
    compiled template.
  - `DeliveryPlanner` and `DigestStage` keep the per-channel cache when the flag is false. The delivery id is still created before
    rendering.
  - p5-d8's webhook template needs per-delivery rendering, because its body carries `id = delivery.id`. Routes usually have one webhook
    target, so the cost stays per recipient. Email fan-out (Q13: one target per recipient) uses templates that don't name `delivery`, so
    it renders once.
  - Injecting the id after rendering was rejected: it is channel-specific body surgery, a new mechanism.
  - Tests:
    - a template without `delivery` across N destinations renders once (count renders through a test hook);
    - one with it renders N times, each with its own id;
    - a digest behaves the same way.
- **Route recipient by key, in escalation steps (decision G5):**
  - `EscalationRules` accepts `{kind: route, key}` in a policy step.
  - The step delivers to that route's targets **regardless of its `Match`**, as legacy steps send to endpoints "whatever events they
    take otherwise".
  - A missing or disabled route reaches nobody: audited, and the next step runs at once, which is the existing rule.
  - **Not deduplicated against earlier steps (PR #3 round 2, 26 Nov).**
    - A by-key route named in a step is planned once *per step*, keyed `(NamedAs, EscalationStep)`. The existing `RecipientNamed`
      unique index already enforces that.
    - It is sent even when the same route was reached at firing or by an earlier step. Legacy sends `alert.escalated` to every
      endpoint a step names, and p5-d8's template marks the body as escalated (`escalation.step`).
    - People resolved by a step keep "nobody twice".
    - Test: a route reached at firing and named by step 1 gets the firing delivery and one escalated delivery; the same step run twice
      still gives one.
  - Request recipients still refuse `key` on `route`; the producer API is unchanged.
  - `{kind: route}` without a key keeps its present meaning.
- Tests:
  - `TemplateRendererTests` (variables, sandbox check);
  - `EscalationTests` (a step to a route by key, ignoring its match; missing or disabled route);
  - `ConfigurationApiTests`, or the existing configuration tests (alias rows refused with `managed_by_alias`; a body's `managedBy`
    ignored; provisioning and alias rows leave each other alone).

#### M46-1 (notifications repo, after M46-0; before M46b and M47): route digest (decision G2)

- **Why:** design §9 tables already list `routes.DigestSeconds`, but nothing sets or reads it. Legacy's per-endpoint
  `GroupWindowSeconds` (0–3600) gathers waiting deliveries of the same endpoint and event into one grouped payload
  (`GatherGroupAsync`, `NotificationView.Group`).
- **Change:**
  - `PutRoute` (and its API body) takes `digestSeconds` (0–3600; 0 or null means no digest).
  - The delivery planner sends a route recipient whose route has `DigestSeconds > 0` into a digest keyed `by = route`,
    `key = {routeId}:{type}`, with a window of `DigestSeconds`. It reuses `Digest`, its advisory lock and `DigestStage`.
  - A type's own workflow `digest` step, if it has one, applies first; the route digest applies at delivery planning. Each recipient is
    digested at most once.
  - The digest's delivery renders with `items`, and M46a's webhook template renders legacy's group shape from `items`.
- **Tests:** `RouteDigestTests` (window, one delivery per route and type, items, the bound of 100, a resolve mid-window cancels only
  closed members, no double digest with a workflow digest).
- **M46a meanwhile** reports an endpoint with `GroupWindowSeconds > 0` as `pending_feature` (not `conflict`), and maps it fully once
  M46-1 lands.
- Timing differs from legacy at the window boundary. This is the digest-boundary rule p5-d7 already names, so it is not an owner
  question.

#### M46a (Observability, new project `src/Juice.Observability.Notifications.Migration`)

- **`EndpointMapping`** (pure; I66):

  | Legacy field | Maps to |
  |---|---|
  | endpoint | integration (webhook, slack, teams or email by kind) + target (URL, or secret ref) + route |
  | `Events` | route `type in(…)` (`alert.firing` → `observability.alert.firing`, …) |
  | `RuleKeys` | `rule in(…)` |
  | `Environments` | `environment in(…)` |
  | `MinimumSeverity` | `severity in(levels ≥ it)` |
  | `GroupWindowSeconds` | route `digestSeconds` (M46-1; reported as `pending_feature` until it lands) |
  | email `Recipients` (1–20) | **one target per recipient** (decision G3): keys `{key}`, `{key}-2` … `{key}-20`, listed by the route in recipient order; `Unmap` reads them back in that order |
  | `Enabled` | `Enabled` |

  - Keys: integration key = route key = endpoint key, and the first target key = endpoint key. When a suffix would pass 63 characters,
    or a suffixed key is taken, the report says `conflict`.
  - **Keys starting with a digit (decision G4):** legacy allows `^[a-z0-9][a-z0-9-]{1,62}$`; notifications requires a letter first.
    Report them as `conflict`, with the reason `key_starts_with_digit`; an admin renames the endpoint before applying. The alias refuses
    to create such a key, with `invalid_configuration` naming the rule (Q14).
  - `ManagedBy = webhooks-alias`.
  - **`Unmap` is the exact inverse** (proof point 5).
- **`PolicyMapping`:**
  - Steps' absolute `AfterMinutes` (from firing) become relative (`a[0], a[1]-a[0], …`).
  - Steps naming `EndpointKeys` become recipients `{kind: route, key}`.
  - `StopOnAcknowledge` is kept.
  - `MinimumSeverity`, `RuleKeys`, `Environments` and `Enabled` stay **in Observability** as the adapter's selection inputs (M45), so the
    notifications policy has the steps only.
  - **Decreasing** step times are refused in the report (Q3, clarified 26 Nov). **Equal** times map to a relative wait of 0, which
    notifications allows (`afterMinutes` 0–10080). Both steps then fire in the same pass, as legacy does via `Max(0, …)`, and the inverse
    (cumulative sums) is exact.
- **`SecretMapping`:** `JUICE_WEBHOOK_*` becomes `env:`, and `ApiSecretDirectory` becomes `file:`. No value is read (I70).
- **`AllowlistMapping`:** becomes `destination_allowlist` rows.
- **`DefaultTemplates`**, ported from `ChannelFormatter`:
  - webhook: a Scriban template that renders the legacy payload exactly, with `id = delivery.id`,
    `type = escalation ? "alert.escalated" : event` and `escalation {policy, step}`;
  - Slack, Teams and email: the formatter's text.
  - They are delivered as `TypeDeclaration` templates for M45's types (M46b wires them).
- **`MigrationPlanner`:**
  - reads the platform rows and the notifications rows (`ManagedBy = webhooks-alias`);
  - produces a report: per endpoint, policy and allowlist entry, one of `create`, `update`, `unchanged` or `conflict` (the key is used by
    an `api` or `config` row; overlapping policies, Q1);
  - **apply** runs every write for one tenant in **one `NotificationsDbContext` transaction**. Juice's TransactionBehavior joins an open
    transaction, so several commands commit together.
  - Re-running after apply gives all `unchanged`.

#### M46b (wave 2, after M45)

- **Migrate command (I70):**
  - `POST /api/v1/tenants/{id}/notifications/migrate` with `{ apply: bool }`, platform `admin` policy; returns the report;
  - the host command `Juice.Observability.Host notifications migrate [--apply] [--tenant <id>]` (new argument handling in `Program.cs`;
    it exits after running).
- **Alias (I69):** `WebhookEndpoints.cs` keeps its routes and shapes. Each write is a triple write through `EndpointMapping` in one
  notifications transaction. Reads come from notifications config plus delivery history (`DeliveryHistory` reader). Every answer carries
  `Deprecation: true` and `Link: <…/notifications/…>; rel="successor-version"`.
- **Alias decisions (26 Nov, from dev-c's Q-A to Q-D; none is an owner question).**
  - **Q-A, writes by mode: one transaction, not dual-write across two.**
    - In `legacy` and `shadow`, the alias writes the legacy `webhook_endpoints` row **and** the notifications triple **in the same
      platform transaction**. In `new`, it writes the triple only.
    - **How.** A new public Embedded API, `INotificationsHostScope.RunAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>>, ct)`.
      It runs `work` in a scope whose `NotificationsDbContext` is on the host's connection and enlisted in its open transaction
      (`INotificationTransaction`), then saves and saves the outbox, and never commits. That is exactly what
      `EmbeddedNotificationClient.InHostTransactionAsync` does today.
    - The client is refactored onto it. With no transaction open, the call is refused with `no_transaction`.
    - The configuration commands then run there. Their TransactionBehavior sees the enlisted transaction and only runs the handler, so
      Coexistence doesn't get in the way.
    - **Owner:** dev-c, as a notifications PR "M46-2 host scope" (Embedded only; `EmbeddedHostTests`: a rollback undoes both sides, and
      a failed notifications command rolls back the legacy row).
    - **No two-transaction fallback:** a partial failure must not exist, so the migrate tool's re-sync is a repair tool, not the plan.
    - M46a's apply may use the same scope.
  - **Q-B, ids: stable across the switch.**
    - The alias endpoint id is **the integration's id**, and **the integration takes the legacy `WebhookEndpoint.Id`**, both at
      migration and when the alias creates an endpoint in `legacy` or `shadow` (both rows written with one id).
    - In `new`, a new endpoint gets a fresh v7 id, and there is no legacy row.
    - `PutIntegration` gains a public init-only `Guid? Id`, under the same rule as `ManagedBy`: set by in-process callers only, never
      bound by the API, used only on create, and refused if the id is taken.
    - Lookup by id reads the integration (`ManagedBy = webhooks-alias`) in every mode, so it survives M50.
    - Email endpoints have one integration and N targets (G3), so one id per endpoint still holds.
  - **Q-C, deliveries, test and retry:**
    - **legacy and shadow** (legacy is the sending pipeline; shadow's own deliveries are dry): `webhook_deliveries`, the legacy test
      and retry.
    - **new:** `DeliveryHistory` for the endpoint's integration, and `RetryDelivery`. The **test** goes straight through the provider:
      the alias resolves the integration, target and secret (`ISecretResolver`), builds a `RenderedDelivery` with legacy's
      `TestPayload` (`type = webhook.test`), and calls the `INotificationProvider` that the dispatcher would use (so the provider's
      destination policy and signing apply).
    - The new-mode test **stores nothing**, as legacy's `TestAsync` stores nothing today.
    - **The DTO is the same in every mode.** In `new`, `SuppressedBy` and `GroupedInto` are always null (holds live in
      `notification_holds`, and a digest is one delivery), `EscalationStep` comes from the item's recipient, and `ActionRequestId` from
      the `action` label. The status mapping is a table in the alias:
      - Pending → Pending, Retrying → Pending;
      - Delivered or Accepted → Delivered;
      - Failed, Expired and Cancelled → Failed, keeping the reason;
      - `WouldSend` never appears in `new`.
      - Add the table to `WebhookAliasTests`.
  - **Q-D, the DoD:** `WebhookTests` and `WebhookOperationsTests` run unchanged in `legacy`, and in `new` through I74's switch once
    M45-1 lands. A `shadow` case shows that an alias create writes both sides in one transaction, and that a forced notifications
    failure leaves neither.
- **Secret-reference scope (decision, 26 Nov; replaces `00770e6`'s defaulting).**
  - **Don't widen the notifications API's defaults.** `Delivery:ApiSecretEnvPrefix` and `ApiSecretDirectory` keep their narrow
    defaults, so an admin using the notifications admin (M48) can't name `JUICE_WEBHOOK_*` variables or legacy's directory.
  - **The scope follows the writer (`ManagedBy`), checked when the row is written:**
    - `api` → the `ApiSecret*` rules;
    - `config` → the deployment's, as today;
    - `webhooks-alias` → **the alias's own scope**: new options `Delivery:AliasSecretEnvPrefix` and `Delivery:AliasSecretDirectory`
      (unset means no alias references are allowed). The Observability host sets them from `Webhooks:*` in its registration. That is
      host configuration, not a notifications code default.
  - The alias and the migration tool write with `ManagedBy = webhooks-alias`, so legacy references (`env:JUICE_WEBHOOK_*`, `file:`
    under legacy's directory) are accepted for them only.
  - **API edits of alias rows are already refused** (`managed_by_alias`), so the wider scope can't be reached from the admin.
  - **Dev-c verifies** that secret resolution at send time doesn't re-apply the API prefix. If it does, scope resolution by the row's
    `ManagedBy` the same way.
  - **At M50**, alias rows converted to `api` keep their references; an admin edit after that must use an `ApiSecret*` reference.
    Note it in the M50 runbook.
  - **Tests:**
    - an API `PUT` naming `env:JUICE_WEBHOOK_X` is refused;
    - an alias write naming it is accepted and resolves at send;
    - with the alias options unset, an alias reference is refused;
    - an admin can't edit the alias row.
- **`Webhooks:Endpoints`** configuration is loaded through the alias: a new `AliasProvisioner` file wraps `WebhookProvisioner`.
- **Types get the templates;** M45's types file is edited in M46b.

#### Rules

- **Idempotency:** keyed by endpoint key; `ManagedBy` marks ownership; apply is all-or-nothing per tenant; a re-run is unchanged.
- **Tenancy:** the platform tenant only. The command refuses another tenant id (embedded tenant).
- **Transactions:** the alias and apply run in their own notifications transaction (not the platform's). The legacy rows aren't changed by
  migration.

#### Definition of done

- Proof point 5 (`MigrationTests`: a round trip over every field, re-run unchanged, conflicts reported).
- Proof point 7 (`ReceiverCompatibilityTests`: the sample receiver verifies the signature with the same secret; the body has the legacy
  shape, `type` and a unique `id`; old and new).
- The alias's legacy API tests (`WebhookTests`, `WebhookOperationsTests`) pass against the alias.

#### QA plan

| Class | Cases |
|---|---|
| `EndpointMappingTests` | Every field both ways; every channel kind; severity levels; an empty `RuleKeys` or `Environments` means any. |
| `PolicyMappingTests` | Absolute ↔ relative; equal times map to wait 0 and round-trip; decreasing refused; endpoint keys ↔ route keys. |
| `SecretMappingTests` | Each reference kind; none resolved. |
| `DefaultTemplateTests` | Legacy payload byte-equal modulo `id` and times for firing, resolved and escalated; Slack, Teams and email match `ChannelFormatter` output. |
| `MigrationTests` | Report then apply then report gives unchanged; a conflicting `api` row is reported, not overwritten; a partial failure leaves nothing applied. |
| `ReceiverCompatibilityTests` | As in the DoD. |
| `WebhookAliasTests` | CRUD shapes as before; Deprecation and Link headers; a delivery list read from history; config-declared endpoints loaded through the alias. |
| `TemplateRendererTests` (notifications) | `delivery.id` and `escalation.*` visible, and allowed by `Check`. |

#### Review focus

- The inverse mapping is exact.
- Step-time conversion and spacing equal legacy.
- No secret value is read.
- One transaction per apply.
- The alias never writes the platform's legacy tables after cutover.
- `Deprecation` headers are present.
- The template is byte-compatible (signature over the exact body).

---

## 6. Later waves (outline)

### 6.1 M47: shadow comparison and soak (C, wave 3)

- **`ShadowComparer`**, a leased worker, runs per transition once both pipelines have settled (a grace period).
- **Legacy side:** `webhook_deliveries` by transition, matched by endpoint key and event.
- **New side:** `WouldSend` deliveries of the transition's request, matched by integration key = endpoint key, with escalation steps by
  `(policy, step)`.
- **Body comparison:** modulo ids and times (a JSON canonical diff with an ignore list).
- **Output:** a `shadow_differences` row with the reason; the metric `juice.observability.notifications.shadow.differences`;
  `GET /api/v1/tenants/{id}/notifications/shadow-report` (operate); `IShadowReport` for M49.
- **Explained-difference rules** (p5-d7: "names a rule"):
  - the digest boundary;
  - firing cancelled by resolve (Q2);
  - policy-blocked in legacy (M44 Q7);
  - per-endpoint "told" (Q4).
- **Data:** one platform migration (`shadow_differences`).
- **DoD:** the comparer's tests (every explained rule, plus an unexplained one); the soak starts at 1× with 50 rules and a 15-minute
  failure cycle; the daily report.

### 6.2 M48: admin pages in Juice Console (A, wave 2)

**Host (`Juice.Observability.Api`):**
- `AddJuiceNotificationsAdmin()` and `MapJuiceNotificationsAdmin("/notifications")`, with the route shape per M44 Q5.
- `ObservabilityNotificationsAccess : SingleTenantAdminAccess` maps the roles: `admin` → All, `operator` → Read and Operate,
  `viewer` → None (p5-d6).
- The CORS and auth are the host's.

**Console (`Juice.Observability/console`):**
- Depend on `@juice-js/notifications-admin` (alpha pinned).
- `provideNotificationsAdmin({ apiBase: '/notifications', basePath: '/alerts/notifications', signedIn })`.
- Routes: `NOTIFICATIONS_ADMIN_ROUTES` mounted under `alerts/notifications`.
- Menu: the `notificationsAdminMenus('/alerts/notifications', n, NOTIFICATIONS_ADMIN_PAGES.embedded)` items become the children of an
  "Alerts › Notifications" group in `observabilityMenus()`.
- The existing `notifications` (webhooks) page links to it.

**Journeys:** the 4c `deliveries.mjs`, `configure.mjs` and `secrets.mjs` against Observability's image, plus `no-access.mjs` as a
viewer and an operator journey (reads and retries, configuration refused).

**DoD:** proof point 9.

**Review focus:** the role mapping, no secret in pages, `viewer` sees nothing, the theme follows juice-layout tokens (memory: the theme is
owned by layout).

### 6.3 M49: dead-man path (B, wave 2)

- **M49-0 (notifications):** implement `INotificationsPipelineHealth`, with the shape in §4 (init properties, stages by name):
  - `StageRunner` records `LastPassEndedAt` per stage, and `LastProgressAt` **after each step** (with any outcome), on the service
    clock (monotonic for intervals);
  - `OldestDue` per stage through `ix_*_due`;
  - `Failing` per stage, a capped count through the new partial `ix_*_failing`;
  - one migration;
  - `PipelineHealthTests`: a delivery planner failing every step shows `Failing > 0` while the dispatcher is idle and healthy; a slow
    dispatcher pass (steps of 15 s each) advances `LastProgressAt` after every step; a stopped stage grows `OldestDue`; a held
    escalation (`next_at` null) is neither due nor failing.
- **Observability:**
  - `git mv` `DestinationPolicy.cs` and `WebhookSigner.cs` into `Juice.Observability.Health/Delivery/`;
  - extract the SSRF `SocketsHttpHandler` from `WebhookDispatcher.cs` into `Health/Delivery/SafeHttpClient.cs`;
  - `Webhooks` references Health.
- **`DeadManSender`**, a leased single-replica worker. Its causes are read from the database, so they hold across replicas and don't
  depend on which replica holds the lease:
  - **stalled:** some stage's `OldestDue` is above `DueThreshold` (default 5 min). This is p5-d4's "stalled dispatcher pulse", taken
    from the work rather than the timer. A slow but working dispatcher holds its rows under lease (not due), so it doesn't trip.
  - **failing:** some stage's `Failing` is at or above `FailingThreshold` (default 10) on two reads at least `FailingFor` (default
    10 min) apart.
  - **shadow:** `IShadowReport` failing (a stub until M47).
  - **unreadable:** `ReadAsync` throws or times out (5 s).
  - **not getting out (added 26 Nov, after QA on PR #4).**
    - **The gap.** A provider that rejects every send never shows as `Failing`: attempts back off through `Done()`, so
      `step_failures` stays 0 and `next_at` moves, which keeps `OldestDue` small. And once attempts run out, the deliveries are simply
      `Failed`.
    - **Why the dead-man owns this.** Embedded, events to producers are off (no broker), so `delivery.failed` reaches nobody. Alerting
      on the pipeline's own deliveries would go through the broken path. So the dead-man owns "nothing is getting out".
    - **Two signals, both from the database:**
      - **no success:** in the last `SendWindow` (default 15 min), at least `MinFailedAttempts` (default 5) failed attempts
        (`RetryableFailure`, `PermanentFailure`, `Unknown`) and **zero** `Delivered` or `Accepted` attempts, on two reads at least
        `FailingFor` apart. A single broken endpoint with no other traffic also trips it. That is accepted and documented: no
        notification is getting out.
      - **stuck in retry:** `OldestUndelivered`, the age of the oldest delivery still in flight (`Pending`, `Sending`, `Retrying`) by
        `created_at`, is above `UndeliveredThreshold` (default 30 min). The default sits above a normal retry run, where
        `RetryMax` is 10 min.
    - `WouldSend` makes no attempts, so in `shadow` both signals stay quiet by design. The shadow cause covers that mode.
  - **Contract.** This is an additive notifications follow-up, **M49-0b**, by the author of #4 (dev-c) unless the lead reassigns it.
    `PipelineHealth` gains `Sends`, which is possible without a break because of the init properties:

    ```csharp
    public sealed record SendHealth
    {
        public TimeSpan Window { get; init; }
        public int Succeeded { get; init; }   // Delivered + Accepted attempts in the window
        public int Failed { get; init; }      // RetryableFailure + PermanentFailure + Unknown attempts in the window
        public TimeSpan? OldestUndelivered { get; init; }
    }
    ```

    - **Indexes**, in one migration: `ix_delivery_attempts_at (at)` for the window count, and, if `EXPLAIN` shows the in-flight
      `min(created_at)` scanning, a partial `ix_deliveries_in_flight (created_at) WHERE next_at IS NOT NULL`.
    - The counts are capped (`LIMIT 10000` inside), so a busy deployment's read stays bounded.
    - **Tests (`PipelineHealthTests`):**
      - a provider failing every attempt shows `Succeeded = 0` and a growing `OldestUndelivered`, while `Failing = 0` and `OldestDue`
        stays small;
      - one success in the window clears "no success";
      - `WouldSend` deliveries count in neither signal.
    - **`DeadManSenderTests`:** each new cause opens, is rate limited, and resolves.
- **Pass and progress times** (`LastPassEndedAt`, `LastProgressAt`) are reported in readiness and the dead-man body, for diagnosis
  only. They are per replica, so they never trigger a cause alone.
- **Documented minimum:** `DueThreshold` must be at least 2 × the longest single step (SMTP about 27 s plus recording) and at least 2 ×
  the stage poll interval. The options check refuses values below 2 min.
- **Sending:** one endpoint (`Notifications:DeadMan`: URL, secret ref), signed, through the SSRF client. At most once per 15 minutes per
  cause, with a resolve when the cause clears.
- **State is in memory** under the lease. A failover may resend once, which is acceptable for an alarm; no migration.
- **Reconcile on taking the lease (decision, 26 Nov: option b).**
  - **When.** On its first pass after *acquiring the lease*, the holder, and only the holder (others send nothing), does a reconcile.
    This covers a process start and a failover alike.
  - **What it sends:**
    - `resolved` for every cause not standing at that pass;
    - `firing` for every cause that is standing;
    - each with `"reconcile": true` in the body.
  - The rate limit per cause starts from these posts.
  - **Receiver contract** (documented with the signature scheme): a resolve for a cause that isn't open is a no-op. Each post carries
    the cause and a fresh `id`; receivers dedupe on `id` and keep the latest state per cause.
  - **Cost:** at most one post per cause (four or five) per lease acquisition. A lease that flaps can repeat it, which is accepted.
  - **Tests:**
    - a restart after a cause cleared posts its resolve once;
    - a standing cause re-fires once;
    - a non-holder posts nothing;
    - a second pass doesn't repeat the reconcile.
- **Readiness** reports it (a `worker_heartbeats` entry plus a health check tag).
- **Drill** in `drills.md`: stop the dispatcher, see the dead-man arrive, restart, see it resolve.
- **DoD:** proof point 10 (the drill); `DeadManSenderTests` (each cause, rate limit, resolve, SSRF refusal of a private address,
  signature).
- **Review focus:** the alarm must not depend on the pipeline. It doesn't use `INotificationClient` and has no notifications DB writes;
  if the read of `INotificationsPipelineHealth` fails, that itself counts as a cause.

### 6.4 M50: cutover and removal (B, wave 4)

- Soak report accepted (p5-g2); `new` becomes the default.
- **No duplicates across the switch (decision, 26 Nov: option a, from reviewer-2 on #12; not an owner question, because it keeps p5-d8's
  "receivers see no difference").**
  - **The gap.** Deciding dry when a delivery is planned leaves work accepted in `shadow` but planned after the switch to go out for
    real, after legacy already sent it:
    - a route digest (up to 3600 s) or a storm digest still open at the switch;
    - recipients behind a workflow `delay` or `throttle`.
  - **Rule: dry is stamped on the request at intake** (`requests.dry_run`, from `Delivery:DryRun` at acceptance). A delivery is dry
    when either of these holds:
    - it is for the request's **own recipients** and the request was accepted dry, whatever the mode is now;
    - it is for an **escalation step's recipients** and the mode **when the step is planned** is dry. Legacy's escalation stops at
      cutover, so a step of an alert that is open across the switch must page for real. Stamping it by the request would lose it.
  - **Digests keep dry and real members apart:** `digests.dry_run` is part of the open-digest unique key (type, by, key, `dry_run`).
    A member joins the digest whose flag matches its own; that flag is computed by the rule above. A digest's delivery takes the digest's
    flag, so a digest open at the switch closes dry, and new members after the switch open a real one.
  - **Refinement (from the #13 review, 26 Nov): stamp the recipient, not the delivery planning.**
    - **The gap.** The escalation rule above, applied at delivery planning, misses a step recipient planned in `shadow` but
      delivery-planned after the switch (deferred by quiet hours, a throttle, a busy notification). It would go out for real, though
      legacy already sent it.
    - **Fix:** `notification_recipients.dry_run` is set **when the recipient is created**:
      - the notification's own recipients copy `requests.dry_run`;
      - an escalation step's recipients take `Delivery:DryRun` at the moment the planner creates them.
    - The delivery planner and the digest membership then read **only the recipient's flag**: one rule, no mode read at delivery time.
    - This goes in M44-2b (one more column in its migration). If M44-2b has merged, it is a small follow-up by the same author, before
      the soak.
    - Test: a step recipient created dry and deferred past the switch is `WouldSend`; one created after the switch is real.
  - **Idempotency keys across the switch (from the #13 review, 26 Nov).**
    - A request accepted dry keeps its key. After cutover, a resend with that key is answered as a duplicate and never sent. **Intake
      keeps that rule**, because treating a dry original as "no duplicate" would need a second row under a unique key, or rewriting
      keys, and it would break exactly-once for every producer.
    - **The guarantee is the producer's.** Observability's adapter never re-sends a shadow-era transition:
      - an outbox redelivery finds `NotificationsPlannedAt` set and does nothing;
      - a transition held in `notification_holds` during `shadow` was not sent then, so its release after cutover is its first
        request. Legacy's matching `Suppressed` row is dropped at the switch.
    - **Made visible:** `NotificationAccepted` gains `bool DryRun { get; init; }` (the original was accepted dry). It is additive, an
      init property on the published record, in M44-2b.
      - The adapter treats `Duplicate && DryRun` in `new` as an invariant breach: a warning, the metric
        `juice.observability.notifications.dry_duplicates`, and an M50 check that it stays 0.
      - The HTTP duplicate answer (200) carries `dryRun` too.
    - Test (Observability): a held transition captured in `shadow` and released after the switch is sent once, for real.
  - **Calls parked during `shadow` and replayed after the switch (from dev-b, 26 Nov).**
    - **The risk.** A call parked while the pipeline was unavailable, if replayed after the switch, would send for real a transition
      that legacy already sent in `shadow`.
    - **Dropping the call is wrong:** without the request, the new pipeline has no correlation for an alert open across the switch, and
      its escalation (legacy's stops at cutover) would never page.
    - **Rule:** the parked row stores **the pipeline mode when it was parked**.
      - **`SendAsync` parked in `shadow`** is replayed with `NotificationToSend.DryRun = true`. Its own recipients are dry (no
        duplicate). Its escalation steps after the switch are real, by the recipient rule above, so the alert still escalates.
      - **Lifecycle calls** (acknowledge, resolve, cancel, hold, release) are **replayed as they are, in any mode**. They only change
        state, and the new pipeline needs that state to stop or hold escalations that will now page for real.
      - Replay keeps the parked order per correlation.
    - **Contract** (Abstractions, M44-2b): `NotificationToSend.DryRun { get; init; }` (bool, default false). The effective flag is
      `Delivery:DryRun || DryRun`: a request can ask to be dry, never to be real while the host is dry, so `shadow` stays safe. It is
      in the HTTP body too (`dryRun`), as I58's contract parity requires; it is harmless for any producer, whose own request then isn't
      sent.
    - **Tests (Observability):**
      - a firing parked in `shadow` and replayed in `new` is `WouldSend` for its own recipients, and its first escalation step after
        the switch is sent;
      - a resolve parked in `shadow` and replayed in `new` stops that escalation;
      - a send parked in `new` is real.
    - **Tests (notifications):** `DryRun = true` with the option off gives a dry request; `DryRun = false` with the option on is still
      dry.
  - **Transitions kept while the pipeline was down (M45-3, confirmed 26 Nov, with one correction).**
    - **Same principle as parked sends.** A firing or resolve kept as a `notification_hold` because the pipeline was unavailable was
      already sent by legacy in `shadow`. Released after the switch, it is replayed with `DryRun = true`, so its escalation after the
      switch is still real.
    - **Correction:** don't encode this as "null means real".
      - Every hold row stores **`reason`**: `silence` or `pipeline_unavailable`.
      - It also stores **`pipeline`**, the mode when the row was kept, on every row.
      - The replay is dry **only** for `reason = pipeline_unavailable` and `pipeline = shadow`.
      - A `silence` hold is real in any mode, because legacy held it too, and its `Suppressed` row is dropped at the switch.
      - When both apply (silenced while the pipeline is down), `silence` wins, as legacy did not send it either.
    - **Tests:**
      - a pipeline-unavailable hold kept in `shadow` and released in `new` is `WouldSend` for its own recipients, with its first
        escalation step real;
      - a silence hold kept in `shadow` and released in `new` is sent once;
      - a hold kept in `new` is real.
  - **Kept:** the delivery's own `dry_run`, fixed at planning (retries and replays stay as planned), and the M44-2 guard.
- **M46c: new-mode parity (a gate before `Pipeline: new`, like M45-3; M46b opens as it is).**
  - **B, config-declared webhook rows.**
    - **The gap.** `Webhooks:Endpoints` and `Webhooks:Allowlist` are deployment-owned in legacy, so an admin write gets 409. In `new`,
      the alias writes them as `webhooks-alias`, so an admin write wrongly succeeds.
    - **Decision: a distinct marker, `ManagedBy.AliasConfig = "alias-config"`.** dev-c's `webhooks-alias-config` is 21 characters,
      over the 20-character `managed_by` columns.
    - **Writer:** only `AliasProvisioner` writes it (from `Webhooks:*`).
    - **Refused writers:**
      - the notifications admin API → `managed_by_configuration`, the same code legacy's 409 meant;
      - the alias's HTTP API → 409 as legacy did, with `managed_by_configuration`;
      - the migration tool → `conflict`.
    - **Notifications provisioning** never treats `alias-config` rows as its own file's, so it never prunes or reconciles them; G1's
      "each leaves the others alone" holds.
    - **Secret scope:** the alias's (`Delivery:AliasSecret*`).
    - **At M50:** alias-config rows become `config`, declared in the notifications provisioning file, with the secret re-point rule of
      the runbook step above.
    - Keeping a legacy row only for ownership was rejected: it keeps legacy tables alive in `new` for one flag.
    - **Hand-back (2026-11-27, Notifications #19):** an endpoint dropped from `Webhooks:Endpoints` is handed back by the `AliasHandBack`
      command, which only `alias-config` may send. It moves the integration, its targets and its same-key route to `webhooks-alias`,
      disabled, in the caller's one save. Running it twice changes nothing. It is not an `Owned()` rule, because that would let the alias's
      API edit file-declared rows.
    - **Tests (`OwnershipTests`, `WebhookAliasTests`):** a config-declared endpoint in `new` refuses an admin PUT and an alias PUT; a
      removed config endpoint is removed by `AliasProvisioner` only; notifications provisioning leaves it alone.
  - **C, the legacy escalation-policy API in `new`.**
    - **Decision: dev-c's proposal, with one clarification.**
      - `/escalation-policies` writes **both** in one transaction, through `INotificationsHostScope`: the legacy `escalation_policies`
        row and the notifications policy (`PolicyMapping`, `ManagedBy = webhooks-alias`).
      - Step endpoint keys are validated against legacy `webhook_endpoints` in `legacy` and `shadow`, and against the alias's
        integrations in `new` (endpoint key = integration key).
    - **The clarification:** the legacy row is **not** a workaround. It is the Observability-side home of the selection inputs
      (`MinimumSeverity`, `RuleKeys`, `Environments`, `Enabled`; §5.3 M46a), which `NotificationPlan.MatchingPolicies` and the
      adapter read in every mode.
      - In `new`, its `Steps` are not authoritative; the notifications policy is.
      - **At M50**, `escalation_policies` is **kept** (it isn't a Webhooks table), and its `Steps` column is dropped once the alias is
        removed.
      - Policy keys must also pass the notifications key rule (Q14: a leading digit is a conflict).
    - **Tests:**
      - a policy created in `new` is matched by the adapter and its steps run from the notifications policy;
      - a step naming an unknown endpoint key in `new` is refused;
      - a forced notifications failure leaves neither row.
  - **Scope.** A notifications follow-up, **M44-2b "dry stamp"**, by M44-2's author (dev-a). **It lands before the M47 soak starts**,
    so the soak runs the code that cuts over.
    - It changes nothing in `shadow` (everything is dry) or in a host that never runs dry.
    - It carries one migration: `requests.dry_run`, `digests.dry_run`, and the digest unique index rebuilt.
    - Tests (`DryRunTests`):
      - a request accepted dry with a 1 h delay, planned after the option is turned off, is `WouldSend`;
      - a route digest open at the switch closes dry, and a member joining after the switch goes into a new, real digest;
      - an escalation step of a dry request, planned after the switch, is sent for real;
      - with the option on, an escalation step planned while it is on is dry.
  - **The M50 procedure keeps two checks, without draining:**
    - **Before the switch:** report the dry work still open (requests accepted dry and not finished, open dry digests), for the record.
    - **At the switch:** legacy `Suppressed` deliveries are left to the new path's `notification_holds`, which shadow kept for the same
      transitions, and are dropped on the legacy side, because legacy's worker stops.
    - Option (b) (stop, drain, switch) isn't needed. The longest wait, a delay or a 1 h digest, would make it slow, and stopping intake
      contradicts proof point 2.
- **Runbook step: alias rows → `api` (from the #11 review, 26 Nov).**
  - **The problem.** Converted rows keep sending, because send-time resolution doesn't change. But any API edit except disable is then
    refused as "stored secret out of reach": their references (`env:JUICE_WEBHOOK_*`, `file:` under legacy's directory) are outside
    `Delivery:ApiSecret*`.
  - **The rule:** before converting, every alias row whose reference is out of API scope gets one of two treatments:
    - **re-point** (preferred): copy the secret into an API-scope variable or file (`NOTIFICATIONS_SECRET_*` or `ApiSecretDirectory`),
      update the row's reference to it, and verify a test send;
    - **convert to `config`:** declare the row in the provisioning file with its current reference, owned by the deployment, edited
      there and not through the admin.
  - The migration tool's report lists the rows needing one of these (`secret_out_of_api_scope`). The conversion refuses to run while
    any row has neither.
  - Rows whose references are already in API scope convert directly.
  - Afterwards, unset `Delivery:AliasSecret*` together with the alias's removal at its next major (I69).
- **History copy (I71):** `WebhookDelivery` and `WebhookAttempt` become deliveries, items and attempts with their original ids; resumable
  (a progress row) and skipping copied rows. `HistoryCopyTests` covers a re-run and a resume after a crash.
- Move `SilenceMatcher`, `HeldNotification` and `EscalationDecision` out of Webhooks; remove `Juice.Observability.Webhooks` and its tables
  (a migration, after the copy completes).
- Proof points 1–10 green; the demo script; the acceptance records in both repositories; `design.md` §16–17 and the Observability
  architecture foundation updated.

---

## 7. Cross-cutting notes

1. **One escalation per notification.** Legacy starts every matching policy; the new pipeline runs one per notification (Q1).
2. **Step times.** Legacy measures `AfterMinutes` from firing and spaces late steps; the new pipeline measures from the previous step. They
   are equivalent on time and after a hold (M44 §0), and the conversion is in M46a.
3. **Resolve semantics.** `ResolveAsync` cancels queued firing deliveries, for example inside a digest window. Legacy sends them. This is
   an explained shadow difference, or an owner decision (Q2).
4. **Dead-man state** is in memory, under a leased worker, to avoid a migration collision. A replica failover may send one duplicate
   alarm.
5. **Pins.** Bump the Observability pins only with published alphas; the reviewer checks this on every Observability PR.

---

## 8. Open questions for the owner (each with its recommendation; developers build the recommendation unless told otherwise)

**Decided (owner, 26 Nov 2026):** every recommendation below is accepted, Q1–Q14, together with the M44 defaults in
`m44-architecture.md` (Q1–Q11). Q10 was closed earlier by the architect's ownership decision.

| # | Question | Recommendation |
|---|---|---|
| Q1 | **Several escalation policies matching one alert.** Legacy runs all of them; the new pipeline runs one escalation per notification. | **Phase 5: the migration report refuses overlapping policies** (an admin narrows them first), and the adapter takes the first by key and logs a warning. If a real deployment needs overlap, a later notifications change allows several escalations per notification (drop the unique index; `escalate` with a list). Merging policies automatically changes who gets paged when, so I don't recommend it. |
| Q2 | **A resolve cancels a firing that is still queued** (for example inside its group window). Legacy sends both firing and resolved. | **Accept the new behaviour** (no stale firing after the alert resolved) and list it as an explained shadow difference. The alternative is a firing type without correlation-driven cancellation, which loses resolve-cancels-escalation; I don't recommend it. Also confirm the resolved request carries no correlation key (otherwise the resolve cancels it, or sending it reopens the correlation). |
| Q3 | **Decreasing escalation step times** in legacy (allowed by `Max(0, …)`). | Refuse them in the migration report; an admin fixes the policy. The conversion is otherwise lossless. **Clarified 26 Nov (architect):** "non-increasing" in the first wording was a slip. Only *decreasing* times are refused, because cumulative sums can't reproduce them. *Equal* times convert to wait 0, fire in the same pass as in legacy, and round-trip exactly. This is the intent the owner accepted (refuse what can't map back), so no new owner question. |
| Q4 | **"Told" in held decisions** is per alert in the new pipeline (whether a firing request was sent), not per endpoint (an endpoint added during the silence). | Accept it, as an explained difference. Per endpoint would need Observability to read the notifications delivery history inside a hold decision. |
| Q5 | **Silences that start by time:** held within `HoldPassInterval` (15 s), not at the exact second. | Accept 15 s, configurable. Legacy checks at step time, so a step falling due in that window could escape; the escalation's first step is minutes after firing, so the risk is small. Alternatively, Observability calls `HoldAsync` ahead of time for scheduled silences (more code). |
| Q6 | **Hold survives resolve and reopen** (M44 Q1). | Yes (as designed). M45's `alert_holds` then stays the source of truth for release. |
| Q7 | **Admin URL shape** (M44 Q5): `/notifications/api/v1/...` vs I68's `/api/v1/tenants/{id}/notifications/...`. | The prefix form: no library change. M48 mounts with `apiBase: '/notifications'`. |
| Q8 | **Wave-1 third milestone:** M46a (critical path) or M49 (independent, the owner's example)? | **M46a.** M46 → M47 → the 7-day soak is the longest chain, and starting it a wave earlier saves about a week. M49 needs M45 anyway for its DoD. |
| Q9 | **Restart the soak after a fix?** | Restart only if the fix changes what the new pipeline sends (body, recipients, timing). Fixes to reporting or Console don't restart it. |
| Q10 | **Edits through the notifications admin to alias-owned rows** (`ManagedBy = webhooks-alias`). | **Decided by the architect (G1):** refused with `managed_by_alias` until cutover; after M50, convert the rows to `api`. The owner may still say otherwise. |
| Q11 | **Pin bumps.** Who bumps the notifications alpha pins in Observability? | The lead, or the first engineer who needs a newer alpha, in a one-line commit merged quickly. Others rebase. |
| Q12 | **Juice version move (I73)** inside M45-0 vs a milestone of its own. | Inside M45-0, as its first commit: 10.12.0 → 10.13.1 is a patch line, and the full Observability suite must pass before anything else lands. |
| Q13 | **An email endpoint with several recipients** (up to 20). Legacy sends **one message to all of them**, and each sees the others. The new pipeline sends **one message per recipient** (one target per address, G3). Receivers notice: N messages instead of one; no visible co-recipients; each with its own status, retry and bounce. | **Accept one message per recipient.** It means per-recipient delivery status, bounces that fail one address and not the group, and no address disclosure. The shadow comparer counts it as explained ("email fan-out"). Keeping one message would need a multi-address target and SMTP provider change in notifications (a new mechanism), which I don't recommend. |
| Q14 | **Endpoint keys starting with a digit** (legal in legacy, not in notifications). Migration reports them as conflicts to rename, and the webhooks alias refuses to create them, which is a small break in the alias's contract for scripts. | **Rename at migration and refuse in the alias**, if the owner accepts the break. The alternative is widening the notifications key rule (integrations, targets, routes, policies) to allow a leading digit: backward-compatible, and no alias break, but it touches validation everywhere and needs a check that no matcher or template syntax assumes a letter first. Choose that only if real deployments have such keys; the migration's dry-run report tells us. |
