// Generated from the statements of release/0 (fa74fde, which has the code of dbc383a): the text of each raw-string statement, its holes as @pN, and the
// order of the arguments that fill them. Do not edit by hand: a change to a statement is a change to the golden, in review.
namespace Juice.Notifications.IntegrationTests
{
    public sealed partial class PostgresDialectGoldenTests
    {
        private sealed record Entry(string Text, string[] Args);

        private static readonly IReadOnlyDictionary<string, Entry> Statements = new Dictionary<string, Entry>
        {
            ["InboxIntegrationEnsureAsync"] = new("""
INSERT INTO notifications.integrations (tenant_id, id, key, channel, kind, settings, secret_ref, priority, enabled, managed_by, definition_hash, updated_at)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5::jsonb, NULL, 0, TRUE, @p6, @p7, @p8)
ON CONFLICT (tenant_id, key) DO NOTHING
""", ["tenantId", "id", "key", "channel", "kind", "settings", "managedBy", "kind", "now"]),
            ["InboxGroupsSeedAsync"] = new("""
INSERT INTO notifications.display_groups (tenant_id, id, key, name, position, built_in, updated_at)
SELECT @p0, u.id, u.key, u.name, u.position, TRUE, @p1
FROM unnest(@p2::uuid[], @p3::text[], @p4::text[], @p5::int[]) AS u(id, key, name, position)
ON CONFLICT (tenant_id, key) DO NOTHING
""", ["tenantId", "now", "ids", "keys", "names", "positions"]),
            ["InboxPlaceAsync"] = new("""
SELECT notifications.inbox_group(@p0, @p1) AS "group",
       EXISTS (SELECT 1 FROM notifications.type_display_groups t WHERE t.tenant_id = @p2 AND t.type_key = @p3) AS chosen
""", ["tenantId", "typeKey", "tenantId", "typeKey"]),
            ["InboxRehomeAsync"] = new("""
UPDATE notifications.inbox_items AS i SET group_key = notifications.inbox_group(i.tenant_id, i.type_key)
WHERE i.tenant_id = @p0 AND i.archived_at IS NULL
  AND (@p1::text IS NULL OR i.group_key = @p2) AND (@p3::text IS NULL OR i.type_key = @p4)
  AND i.group_key IS DISTINCT FROM notifications.inbox_group(i.tenant_id, i.type_key)
""", ["tenantId", "groupKey", "groupKey", "typeKey", "typeKey"]),
            ["InboxItemInsertAsync"] = new("""
INSERT INTO notifications.inbox_items (tenant_id, id, subscriber_id, delivery_id, type_key, group_key, title, body, url, actions, actionable,
    priority, created_at, read_at, archived_at, correlation_id, priority_label)
VALUES (@p0, @p1, @p2, @p3, @p4,
    notifications.inbox_group(@p5, @p6),
    @p7, @p8, @p9, @p10::jsonb, @p11, @p12, @p13, NULL, NULL,
    (SELECT r.correlation_id FROM notifications.delivery_items i
     JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
     WHERE i.tenant_id = @p14 AND i.delivery_id = @p15 LIMIT 1),
    -- The sender's word for the item's priority: from a request of that priority, so it never names another.
    (SELECT r.priority_label FROM notifications.delivery_items i
     JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
     WHERE i.tenant_id = @p16 AND i.delivery_id = @p17 AND r.priority = @p18
       AND r.priority_label IS NOT NULL
     ORDER BY r.accepted_at LIMIT 1))
ON CONFLICT (tenant_id, delivery_id) DO NOTHING
""", ["tenantId", "itemId", "subscriberId", "deliveryId", "type", "tenantId", "type", "title", "body", "url", "actions", "actionable", "priority", "now", "tenantId", "deliveryId", "tenantId", "deliveryId", "priority"]),
            ["InboxInteractionInsertAsync"] = new("""
INSERT INTO notifications.interactions (tenant_id, id, inbox_item_id, delivery_id, correlation_id, subscriber_id, kind, action_id, at)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8)
ON CONFLICT (tenant_id, inbox_item_id, kind, action_id) DO NOTHING
""", ["tenantId", "id", "itemId", "deliveryId", "correlationId", "subscriberId", "kind", "actionId", "now"]),
            ["InboxItemRestoreAsync"] = new("""
UPDATE notifications.inbox_items AS i
SET group_key = CASE WHEN i.archived_at IS NULL THEN i.group_key ELSE notifications.inbox_group(i.tenant_id, i.type_key) END,
    archived_at = NULL
WHERE i.tenant_id = @p0 AND i.subscriber_id = ANY(@p1) AND i.id = @p2
""", ["tenantId", "subscriberIds", "itemId"]),
            ["CorrelationUpsertAsync"] = new("""
INSERT INTO notifications.correlations (tenant_id, id, application_id, key, state, created_at, last_request_at, updated_at)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)
ON CONFLICT (tenant_id, application_id, key) DO NOTHING
""", ["tenantId", "id", "applicationId", "key", "open", "now", "now", "now"]),
            ["CorrelationEscalationsFenceAsync"] = new("""
UPDATE notifications.escalations e
SET claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @p0
WHERE e.tenant_id = @p1 AND e.correlation_id = @p2 AND e.state = @p3
""", ["now", "tenantId", "correlationId", "running"]),
            ["CorrelationEscalationsResumeAsync"] = new("""
UPDATE notifications.escalations e
SET next_at = @p0, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @p1
WHERE e.tenant_id = @p2 AND e.correlation_id = @p3 AND e.state = @p4 AND e.held_at IS NOT NULL
""", ["now", "now", "tenantId", "correlationId", "running"]),
            ["CorrelationEscalationsStopOnAcknowledgeAsync"] = new("""
UPDATE notifications.escalations e
SET state = @p0, stop_reason = @p1, next_at = NULL, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @p2
FROM notifications.escalation_policies p
WHERE e.tenant_id = @p3 AND e.correlation_id = @p4 AND e.state = @p5
  AND p.tenant_id = e.tenant_id AND p.id = e.policy_id AND p.stop_on_acknowledge
""", ["stopped", "acknowledged", "now", "tenantId", "correlationId", "running"]),
            ["CorrelationStopRecipientsAsync"] = new("""
UPDATE notifications.notification_recipients x
SET outcome = @p0, next_at = NULL, claimed_by = NULL, lease_until = NULL, version = x.version + 1
FROM notifications.notifications n
JOIN notifications.requests r ON r.tenant_id = n.tenant_id AND r.id = n.request_id
WHERE x.tenant_id = @p1 AND n.tenant_id = x.tenant_id AND n.id = x.notification_id AND r.correlation_id = @p2
  AND (x.outcome = ANY(@p3) OR x.next_at IS NOT NULL) -- RecipientPlanning: more could still be planned for them
""", ["cancelled", "tenantId", "correlationId", "stillPlanned"]),
            ["CorrelationStopNotificationsAsync"] = new("""
UPDATE notifications.notifications n
SET state = @p0, next_at = NULL, claimed_by = NULL, lease_until = NULL, version = n.version + 1, step_entered_at = NULL, updated_at = @p1
FROM notifications.requests r
WHERE n.tenant_id = @p2 AND r.tenant_id = n.tenant_id AND r.id = n.request_id AND r.correlation_id = @p3
  AND n.state IN (@p4, @p5)
""", ["cancelled", "now", "tenantId", "correlationId", "planning", "running"]),
            ["CorrelationStopDeliveriesAsync"] = new("""
UPDATE notifications.deliveries d
SET status = @p0, next_at = NULL, completed_at = @p1, last_error = @p2, version = d.version + 1, failure_check_due = TRUE, tenant_held = FALSE
WHERE d.tenant_id = @p3 AND d.status IN (@p4, @p5) AND (d.lease_until IS NULL OR d.lease_until <= @p6)
  AND EXISTS (SELECT 1 FROM notifications.delivery_items i JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
              WHERE i.tenant_id = d.tenant_id AND i.delivery_id = d.id AND r.correlation_id = @p7)
  -- A digest carrying another request with no correlation, or one still open, goes out: only what is wholly closed is cancelled.
  AND NOT EXISTS (SELECT 1 FROM notifications.delivery_items i JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                  LEFT JOIN notifications.correlations c ON c.tenant_id = r.tenant_id AND c.id = r.correlation_id
                  WHERE i.tenant_id = d.tenant_id AND i.delivery_id = d.id AND r.correlation_id IS DISTINCT FROM @p8
                    AND (r.correlation_id IS NULL OR c.state NOT IN (@p9, @p10)))
""", ["cancelled", "now", "reason", "tenantId", "pending", "retrying", "now", "correlationId", "correlationId", "resolved", "closed"]),
            ["CorrelationStopEscalationsAsync"] = new("""
UPDATE notifications.escalations e
SET state = @p0, stop_reason = @p1, next_at = NULL, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @p2
WHERE e.tenant_id = @p3 AND e.correlation_id = @p4 AND e.state = @p5
""", ["stopped", "stopReason", "now", "tenantId", "correlationId", "running"]),
            ["RouteTargetsReleaseStaleAsync"] = new("""
WITH consulted AS (
    SELECT r.id, r.targets FROM notifications.routes r
    WHERE r.tenant_id = @p0
      AND r.id IN (SELECT route_id FROM notifications.route_targets WHERE tenant_id = @p1 AND target_id = ANY(@p2))
    FOR SHARE)
DELETE FROM notifications.route_targets rt
USING consulted r, notifications.integration_targets t
WHERE rt.tenant_id = @p3 AND rt.target_id = ANY(@p4) AND r.id = rt.route_id
  AND t.tenant_id = rt.tenant_id AND t.id = rt.target_id
  AND NOT (t.key = ANY(r.targets))
""", ["tenantId", "tenantId", "targetIds", "tenantId", "targetIds"]),
            ["ChatContactPointUpsertAsync"] = new("""
INSERT INTO notifications.contact_points AS c (tenant_id, id, subscriber_id, channel, address, address_hash, key_id, masked, verified_at, verified_by, health, created_at)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11)
ON CONFLICT (tenant_id, subscriber_id, channel, address_hash)
DO UPDATE SET verified_at = @p12, verified_by = @p13, health = @p14, health_reason = NULL, health_changed_at = @p15
""", ["tenantId", "id", "subscriberId", "channel", "address", "addressHash", "keyId", "masked", "now", "linkedBy", "health", "now", "now", "linkedBy", "health", "now"]),
            ["VerificationAllowanceTakeAsync"] = new("""
UPDATE notifications.subscribers
SET verification_window_start = CASE WHEN verification_window_start IS NULL OR verification_window_start <= @p0 THEN @p1 ELSE verification_window_start END,
    verifications_in_window = CASE WHEN verification_window_start IS NULL OR verification_window_start <= @p2 THEN 1 ELSE verifications_in_window + 1 END
WHERE tenant_id = @p3 AND id = @p4
  AND (verification_window_start IS NULL OR verification_window_start <= @p5 OR verifications_in_window < @p6)
""", ["hourAgo", "now", "hourAgo", "tenantId", "subscriberId", "hourAgo", "sendsPerHour"]),
            ["VerificationCodeUpsertAsync"] = new("""
INSERT INTO notifications.contact_verifications AS v (tenant_id, contact_point_id, code_hash, sent_at, expires_at, tries)
VALUES (@p0, @p1, @p2, @p3, @p4, 0)
ON CONFLICT (tenant_id, contact_point_id) DO UPDATE SET code_hash = excluded.code_hash, sent_at = excluded.sent_at,
    expires_at = excluded.expires_at, tries = 0
WHERE v.sent_at <= @p5
""", ["tenantId", "contactPointId", "codeHash", "now", "expires", "resendBefore"]),
            ["ApplicationTenantLinkAsync"] = new("""
INSERT INTO notifications.application_tenants (application_id, tenant_id, linked_at) VALUES (@p0, @p1, @p2)
ON CONFLICT DO NOTHING
""", ["applicationId", "tenantId", "linkedAt"]),
            ["VerificationAllowanceGiveBackAsync"] = new("""
UPDATE notifications.subscribers SET verifications_in_window = verifications_in_window - 1
WHERE tenant_id = @p0 AND id = @p1 AND verifications_in_window > 0
  AND verification_window_start > @p2
""", ["tenantId", "subscriberId", "since"]),
            ["ApplicationEnsureAsync"] = new("""
INSERT INTO notifications.applications (id, key, name, client_id, broker_user, enabled, created_at, updated_at)
VALUES (@p0, @p1, @p2, @p3, NULL, TRUE, @p4, @p5)
ON CONFLICT DO NOTHING
""", ["id", "key", "name", "clientId", "now", "now"]),
            ["ApplicationRenameAsync"] = new("""
UPDATE notifications.applications SET name = @p0, updated_at = @p1
WHERE key = @p2 AND client_id = @p3 AND name <> @p4
""", ["name", "now", "key", "clientId", "name"]),
            ["EmbeddedApplicationTenantLinkAsync"] = new("""
INSERT INTO notifications.application_tenants (application_id, tenant_id, linked_at)
VALUES (@p0, @p1, @p2)
ON CONFLICT DO NOTHING
""", ["applicationId", "tenantId", "linkedAt"]),
            ["DeviceRegisterAsync"] = new("""
INSERT INTO notifications.device_registrations AS d (tenant_id, id, subscriber_id, platform, app_id, token, token_hash, key_id, locale, created_at, last_seen_at)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10)
ON CONFLICT (tenant_id, platform, app_id, token_hash) DO UPDATE
    SET subscriber_id = excluded.subscriber_id, token = excluded.token, key_id = excluded.key_id,
        locale = COALESCE(excluded.locale, d.locale), -- a refresh without one keeps the one it had
        last_seen_at = excluded.last_seen_at
RETURNING d.id, d.created_at, d.locale
""", ["tenantId", "id", "subscriberId", "platform", "appId", "token", "tokenHash", "keyId", "locale", "now", "now"]),
            ["DevicePruneAsync"] = new("""
DELETE FROM notifications.device_registrations
WHERE tenant_id = @p0 AND id IN (
    SELECT id FROM notifications.device_registrations WHERE tenant_id = @p1 AND subscriber_id = @p2
    ORDER BY last_seen_at DESC, id DESC OFFSET @p3)
""", ["tenantId", "tenantId", "subscriberId", "keep"]),
            ["DeviceSweepAsync"] = new("""
DELETE FROM notifications.device_registrations
WHERE (tenant_id, id) IN (SELECT tenant_id, id FROM notifications.device_registrations WHERE last_seen_at < @p0 LIMIT @p1)
""", ["unseen", "batch"]),
            ["SubscriberRolesRecordAsync"] = new("""
WITH gone AS (
    DELETE FROM notifications.subscriber_roles
    WHERE tenant_id = @p0 AND subscriber_id = @p1 AND NOT (role = ANY(@p2::text[]))
)
INSERT INTO notifications.subscriber_roles (tenant_id, subscriber_id, role, seen_at)
SELECT @p3, @p4, r.role, @p5 FROM unnest(@p6::text[]) WITH ORDINALITY AS r(role, n) ORDER BY r.n
ON CONFLICT (tenant_id, subscriber_id, role) DO UPDATE SET seen_at = excluded.seen_at
""", ["tenantId", "subscriberId", "roles", "tenantId", "subscriberId", "now", "roles"]),
            ["ResolverDisableAsync"] = new("""
UPDATE notifications.recipient_resolvers
SET enabled = FALSE, definition_hash = @p0, updated_at = @p1
WHERE tenant_id = @p2 AND key = @p3 AND kind = @p4 AND managed_by = @p5 AND enabled
""", ["definitionHash", "now", "tenantId", "key", "key", "managedBy"]),
            ["ResolverEnsureAsync"] = new("""
INSERT INTO notifications.recipient_resolvers AS c (tenant_id, id, key, kind, handles, settings, secret_ref, enabled, managed_by, definition_hash, updated_at)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5::jsonb, NULL, @p6, @p7, @p8, @p9)
ON CONFLICT (tenant_id, key) DO UPDATE
    SET enabled = excluded.enabled, handles = excluded.handles, managed_by = excluded.managed_by, definition_hash = excluded.definition_hash,
        updated_at = excluded.updated_at
    WHERE c.kind = excluded.kind
      AND (c.enabled, c.handles, c.managed_by, c.definition_hash) IS DISTINCT FROM (excluded.enabled, excluded.handles, excluded.managed_by, excluded.definition_hash)
""", ["tenantId", "id", "key", "key", "handles", "settings", "enabled", "managedBy", "definitionHash", "now"]),
            ["SubscribersUpsertAsync"] = new("""
INSERT INTO notifications.subscribers AS s (tenant_id, id, source, external_id, name, locale, time_zone, created_at, version)
SELECT @p0, u.id, u.source, u.external_id, u.name, u.locale, u.time_zone, @p1, 0
FROM unnest(@p2::uuid[], @p3::text[], @p4::text[], @p5::text[], @p6::text[], @p7::text[])
    AS u(id, source, external_id, name, locale, time_zone)
ON CONFLICT (tenant_id, source, external_id) DO UPDATE
    SET name = COALESCE(excluded.name, s.name), locale = COALESCE(excluded.locale, s.locale),
        time_zone = COALESCE(excluded.time_zone, s.time_zone)
    WHERE (excluded.name IS NOT NULL AND excluded.name IS DISTINCT FROM s.name)
       OR (excluded.locale IS NOT NULL AND excluded.locale IS DISTINCT FROM s.locale)
       OR (excluded.time_zone IS NOT NULL AND excluded.time_zone IS DISTINCT FROM s.time_zone)
""", ["tenantId", "now", "ids", "sources", "externalIds", "names", "locales", "timeZones"]),
            ["ContactPointsStoreAsync"] = new("""
INSERT INTO notifications.contact_points AS c (tenant_id, id, subscriber_id, channel, address, address_hash, key_id, masked, verified_at, verified_by, health, created_at)
SELECT @p0, u.id, u.subscriber_id, u.channel, u.address, u.address_hash, @p1, u.masked,
    CASE WHEN u.verified THEN @p2 END, CASE WHEN u.verified THEN u.source END, @p3, @p4
FROM (
    -- Each new address ranked among the person's new ones only: those they have already count once, in count(*) below.
    SELECT k.*, row_number() OVER (PARTITION BY k.subscriber_id, k.known ORDER BY k.channel, k.address_hash) AS n
    FROM (
        SELECT u.*, EXISTS (SELECT 1 FROM notifications.contact_points e WHERE e.tenant_id = @p5 AND e.subscriber_id = u.subscriber_id
            AND e.channel = u.channel AND e.address_hash = u.address_hash) AS known
        FROM unnest(@p6::uuid[], @p7::uuid[], @p8::text[], @p9::text[], @p10::text[], @p11::boolean[], @p12::text[], @p13::text[])
            AS u(id, subscriber_id, channel, address, address_hash, verified, source, masked)) AS k) AS u
-- One the person has already is updated; a new one only while the person stays within the limit in all, counting the new ones
-- before it in this statement, so a source can't grow a person's list plan after plan.
WHERE u.known
   OR (SELECT count(*) FROM notifications.contact_points e WHERE e.tenant_id = @p14 AND e.subscriber_id = u.subscriber_id) + u.n
        <= @p15
ON CONFLICT (tenant_id, subscriber_id, channel, address_hash) DO UPDATE
    SET verified_at = excluded.verified_at, verified_by = excluded.verified_by
    WHERE c.verified_at IS NULL AND excluded.verified_at IS NOT NULL
""", ["tenantId", "keyId", "now", "health", "now", "tenantId", "ids", "subscriberIds", "channels", "addresses", "addressHashes", "verified", "sources", "masks", "tenantId", "maxPerPerson"]),
            ["StormMinuteCountAsync"] = new("""
INSERT INTO notifications.route_minutes AS m (tenant_id, route_key, minute, count) VALUES (@p0, @p1, @p2, @p3)
ON CONFLICT (tenant_id, route_key, minute) DO UPDATE SET count = m.count + EXCLUDED.count
RETURNING count AS "Value"
""", ["tenantId", "route", "minute", "n"]),
            ["StormStartAsync"] = new("""
INSERT INTO notifications.storms (tenant_id, id, route_key, started_at, last_high_at, peak, digested)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6)
ON CONFLICT (tenant_id, route_key) WHERE ended_at IS NULL DO NOTHING
""", ["tenantId", "id", "route", "now", "now", "peak", "digested"]),
            ["WorkflowThrottleEntryInsertAsync"] = new("""
INSERT INTO notifications.throttle_entries (tenant_id, notification_id, step, type_key, key, window_start)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5)
""", ["tenantId", "notificationId", "step", "typeKey", "key", "windowStart"]),
            ["WorkflowDigestInsertAsync"] = new("""
INSERT INTO notifications.digests (tenant_id, id, type_key, "by", key, state, opens_at, closes_at, members, version, next_at, step_failures, dry_run)
VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, 0, 0, @p8, 0, @p9)
""", ["tenantId", "id", "typeKey", "by", "key", "open", "now", "closes", "closes", "dryRun"]),
            ["FailureEventMarkedDeliveriesAsync"] = new("""
SELECT tenant_id, id FROM notifications.deliveries WHERE failure_check_due AND id > @p0
ORDER BY id LIMIT @p1 FOR UPDATE SKIP LOCKED
""", ["after", "batch"]),
            ["FailureEventLockRecipientsAsync"] = new("""
SELECT tenant_id, id, failure_raised_at, outcome, next_at FROM notifications.notification_recipients
WHERE tenant_id = @p0 AND id = ANY(@p1) ORDER BY id FOR UPDATE SKIP LOCKED
""", ["tenantId", "recipientIds"]),
            ["RetryLockDeliveriesAsync"] = new("""
SELECT id AS "Value" FROM notifications.deliveries WHERE tenant_id = @p0 AND id = ANY(@p1) ORDER BY id FOR UPDATE
""", ["tenantId", "deliveryIds"]),
            ["RetryLockRecipientsAsync"] = new("""
SELECT r.id AS "Value" FROM notifications.notification_recipients r
WHERE r.tenant_id = @p0 AND r.id IN (SELECT i.recipient_id FROM notifications.delivery_items i WHERE i.tenant_id = @p1 AND i.delivery_id = ANY(@p2))
ORDER BY r.id FOR UPDATE
""", ["tenantId", "tenantId", "deliveryIds"]),
            ["RetryLockRequestsAsync"] = new("""
SELECT q.id AS "Value" FROM notifications.requests q
WHERE q.tenant_id = @p0 AND q.id IN (SELECT i.request_id FROM notifications.delivery_items i WHERE i.tenant_id = @p1 AND i.delivery_id = ANY(@p2))
ORDER BY q.id FOR SHARE
""", ["tenantId", "tenantId", "deliveryIds"]),
            ["RetentionLockRequestAsync"] = new("""
SELECT id AS "Value" FROM notifications.requests WHERE tenant_id = @p0 AND id = @p1 FOR UPDATE
""", ["tenantId", "requestId"]),
            ["InboxGroupForAsync"] = new("""
SELECT notifications.inbox_group(@p0, @p1) AS "Value"
""", ["tenantId", "typeKey"]),
            ["DigestCloseAsync"] = new("""
UPDATE notifications.digests SET state = @p0, closed_at = @p1 WHERE tenant_id = @p2 AND id = @p3 AND state = @p4 AND version = @p5
""", ["closed", "now", "tenantId", "id", "open", "version"]),
            ["DigestClose"] = new("""
UPDATE notifications.digests SET state = @p0, closed_at = @p1 WHERE tenant_id = @p2 AND id = @p3 AND state = @p4 AND version = @p5
""", ["closed", "now", "tenantId", "id", "open", "version"]),
            ["ProducerEventsLockBatchAsync"] = new("""
SELECT * FROM notifications.producer_events ORDER BY created_at, id LIMIT 100 FOR UPDATE SKIP LOCKED
""", []),
            ["FailureEventDueRecipientsAsync"] = new("""
SELECT tenant_id, id, failure_raised_at, outcome, next_at FROM notifications.notification_recipients
WHERE failure_check_due AND {settledPredicate}
ORDER BY id LIMIT 100 FOR UPDATE SKIP LOCKED
""", []),
        };
    }
}
