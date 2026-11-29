# Phase 5 acceptance record

**Status:** 29 November 2026, accepted for release 0.1.0. It records the phase 5 gate (`phase-5-plan.md` §6, gates p5-g1 … p5-g4) as the
phase was built, not as it was first planned: on 28 Nov the owner dropped the soak and the migration because Juice.Observability had no
deployments (security record W-16, accepted 29 Nov). Proof points 5 and 6 were therefore retired, and proof point 7 is shown by tests
instead of a soak. Milestones M43–M56 (commits `55342c9` … `56a059a`), each closed with its review rounds (`tracking.md`, Phase 5).

The Observability side of the gate is `Juice.Observability/docs/notifications-acceptance.md` (M50, 17 proof points, on `release/2.0`).

## 1. The run

From `release/0` at `fa74fde`, on the local stack with the App container stopped (`dotnet test Juice.Notifications.slnx -c Release`,
29 Nov 2026): 979 unit tests pass (10 skipped) and 663 integration tests pass (3 opt-in skips), 0 failed;
built first with `-warnaserror`, 0 errors.

The release build of the same branch (`Build`, run 46240827994, the LICENSE commit `53378ff`) ran the no-stack suite: it failed once on
`WebPushProviderTests.The_browser_decrypts_the_payload_and_the_VAPID_token_verifies` (an `Unknown` outcome where `Accepted` was expected)
and passed on the rerun. That test's flake is deferred #57.

## 2. Proof points

| # | Proof point | Test | Notes |
|---|---|---|---|
| 1 | A notification request commits with its alert transition: a rollback leaves none, a crash after commit still delivers, a duplicate creates no work | `EmbeddedHostTests.A_rolled_back_host_transaction_leaves_no_request`, `…A_committed_request_is_delivered_after_the_host_stops_before_planning_it`, `…The_same_key_twice_is_one_request_and_no_new_work`; Observability `PlanNotifications_DeliveredTwice_PlannedOnce`, `PlanNotifications_TwoReplicasRace_OneRequest` | The "crash" is the host stopping between commit and planning; a new host delivers it. |
| 2 | The alert path never waits on delivery: with the dispatcher stopped or every provider failing, transitions keep committing at the 1× rate | **Not run as a scale test.** | By construction the request is one insert in the host's transaction and no stage runs in it (`EmbeddedHostTests`); the dead-man drill (10) stalls the dispatcher while transitions commit. The 1× scale run with the dispatcher stopped (`scale-tests.md`) was not repeated for 2.0. Open as a follow-up, not a release blocker for 0.1.0. |
| 3 | Silences behave as before: a silenced transition is not sent and is released or dropped by the same rules; an escalation step due under a silence waits and runs on release only if the alert is still open | `CorrelationHoldTests.A_step_due_under_a_hold_waits_for_the_release_then_runs_once_and_the_next_step_is_spaced_from_it`, `…Hold_resolve_release_plans_nothing_and_the_escalation_stops_as_resolved`; `EmbeddedHostTests` hold/release in the host transaction; Observability `HeldNotificationTests` | |
| 4 | Acknowledging stops an escalation whose policy stops on acknowledgement; resolving cancels what is still due | `EscalationTests.Acknowledging_stops_an_escalation_that_stops_on_acknowledgement_and_not_one_that_doesnt`, `…Resolving_stops_an_escalation_before_its_step`; `CorrelationTests.Resolving_cancels_every_waiting_recipient_delivery_and_escalation_and_updates_each_actionable_item`; Observability M50 close `37d1071` (acknowledgement stopping escalation, live) | |
| 5 | ~~Migration is lossless and repeatable~~ | Retired (W-16) | No migration tool: the alias and the tool were built (M46) and removed in M50. |
| 6 | ~~The shadow run matches the old pipeline over the soak~~ | Retired (W-16) | No soak. The three-mode parity suite ran once before removal (Observability `notifications-acceptance.md`: 217 passed per mode on `129185b`). |
| 7 | An existing receiver can't tell: the same secret verifies the signature, and the body has the same shape, `type` and a unique `id` | Observability `BodyParityTests.BodyParity_SlackTeamsEmailWebhook_FrozenFormatter_BytesOrContentEqual`, `DefaultTemplateTests.The_webhook_body_is_the_legacy_payload_byte_for_byte_but_its_id`, `PlanningAndProvisioningTests.Provisioning_FileEndpoint_SendsSigned_ReceiverSeesSameBodyAndSignature` | Webhook and email byte-equal to the frozen 1.x formatter; Slack and Teams content-equal (W-16). |
| 8 | Embedded adds nothing to run: no notifications auth, hub, broker or audit service is registered | `EmbeddedHostTests.The_container_holds_nothing_of_the_service` | With the opt-in inbox (M54) the hub is mapped only when `Notifications:Inbox:Enabled` is set (W-17). There is no separate Strict On-prem compose file to diff; Observability's compose gained no container in phase 5. |
| 9 | Delivery is administered from Juice Console by an Admin, read by an Operator, invisible to a Viewer, and no secret appears | Observability `console/e2e/notifications-admin/` (`configure.mjs`, `deliveries.mjs`, `no-access.mjs`, `secrets.mjs`), M48 | |
| 10 | The pipeline's own failure is reported without it | Observability `DeadManDrill.The_dispatcher_stalls_the_dead_man_arrives_the_dispatcher_recovers_the_dead_man_resolves_Async`, `DeadManSenderTests` | M49. |

## 3. Built in phase 5 beyond the plan

- **Embedded inbox and the Console bell** (M54, W-17): `Juice.Notifications.Inbox`, `subscriber_roles`, the `signed-in` resolver.
- **Inbox actions** (M56, W-21): approve, reject and acknowledge from the bell through the host's own methods.
- **Admin forms** (M55), **send health and versioned tenant settings** (M52), **test stability** (M51).

## 4. Limits

- Proof point 2 has no 2.0 scale run (above).
- SQL Server is phase 4b, in progress; 0.1.0 is PostgreSQL only (D17).
- Mirroring (phase 5b) and the HTTP `INotificationClient` are not built.
- Not tried here: a real Slack, Teams, Telegram, Twilio, FCM, APNs or TLS mail server; providers are proven against stubs and the
  provider contract kit (phase 4).
