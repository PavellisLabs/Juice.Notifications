using Juice.Notifications.Data.Dialect;
using Microsoft.EntityFrameworkCore;

// EF1002: the two raw-string statements below interpolate only an int batch size and a predicate made of the code's own literals
// (RecipientPlanning.SettledSql), as they did at their call sites (which interpolated a constant).
#pragma warning disable EF1002

namespace Juice.Notifications.Data.PostgreSQL
{
    /// <summary>
    /// The pipeline's PostgreSQL statements, moved here from their call sites unchanged: the same text, the same order of parameters. The
    /// golden tests hold them to the text of release 0.
    /// </summary>
    public sealed class PostgresSql : IProviderBoundSql
    {
        public string EfProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";

        public static PostgresSql Instance { get; } = new();

        private readonly PostgresLocks _locks = new();

        public IDbLocks Locks => _locks;

        // ---- Inbox
        public Task<int> InboxIntegrationEnsureAsync(NotificationsDbContext db, Guid tenantId, Guid id, string key, string channel, string kind, string settings,
            string managedBy, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.integrations (tenant_id, id, key, channel, kind, settings, secret_ref, priority, enabled, managed_by, definition_hash, updated_at)
                VALUES ({tenantId}, {id}, {key}, {channel}, {kind}, {settings}::jsonb, NULL, 0, TRUE, {managedBy}, {kind}, {now})
                ON CONFLICT (tenant_id, key) DO NOTHING
                """, ct);

        public Task<int> InboxGroupsSeedAsync(NotificationsDbContext db, Guid tenantId, DateTimeOffset now, Guid[] ids, string[] keys, string[] names, int[] positions,
            CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.display_groups (tenant_id, id, key, name, position, built_in, updated_at)
                SELECT {tenantId}, u.id, u.key, u.name, u.position, TRUE, {now}
                FROM unnest({ids}::uuid[], {keys}::text[], {names}::text[], {positions}::int[]) AS u(id, key, name, position)
                ON CONFLICT (tenant_id, key) DO NOTHING
                """, ct);

        public Task<string> InboxGroupForAsync(NotificationsDbContext db, Guid tenantId, string typeKey, CancellationToken ct)
            => db.Database.SqlQuery<string>($"SELECT notifications.inbox_group({tenantId}, {typeKey}) AS \"Value\"").SingleAsync(ct);

        public Task<GroupPlace> InboxPlaceAsync(NotificationsDbContext db, Guid tenantId, string typeKey, CancellationToken ct)
            => db.Database.SqlQuery<GroupPlace>($"""
                SELECT notifications.inbox_group({tenantId}, {typeKey}) AS "group",
                       EXISTS (SELECT 1 FROM notifications.type_display_groups t WHERE t.tenant_id = {tenantId} AND t.type_key = {typeKey}) AS chosen
                """).SingleAsync(ct);

        public Task<int> InboxRehomeAsync(NotificationsDbContext db, Guid tenantId, string? groupKey, string? typeKey, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.inbox_items AS i SET group_key = notifications.inbox_group(i.tenant_id, i.type_key)
                WHERE i.tenant_id = {tenantId} AND i.archived_at IS NULL
                  AND ({groupKey}::text IS NULL OR i.group_key = {groupKey}) AND ({typeKey}::text IS NULL OR i.type_key = {typeKey})
                  AND i.group_key IS DISTINCT FROM notifications.inbox_group(i.tenant_id, i.type_key)
                """, ct);

        public Task<int> InboxItemInsertAsync(NotificationsDbContext db, Guid tenantId, Guid itemId, Guid subscriberId, Guid deliveryId, string type, string title,
            string body, string? url, string? actions, bool actionable, string priority, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    INSERT INTO notifications.inbox_items (tenant_id, id, subscriber_id, delivery_id, type_key, group_key, title, body, url, actions, actionable,
                        priority, created_at, read_at, archived_at, correlation_id, priority_label)
                    VALUES ({tenantId}, {itemId}, {subscriberId}, {deliveryId}, {type},
                        notifications.inbox_group({tenantId}, {type}),
                        {title}, {body}, {url}, {actions}::jsonb, {actionable}, {priority}, {now}, NULL, NULL,
                        (SELECT r.correlation_id FROM notifications.delivery_items i
                         JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                         WHERE i.tenant_id = {tenantId} AND i.delivery_id = {deliveryId} LIMIT 1),
                        -- The sender's word for the item's priority: from a request of that priority, so it never names another.
                        (SELECT r.priority_label FROM notifications.delivery_items i
                         JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                         WHERE i.tenant_id = {tenantId} AND i.delivery_id = {deliveryId} AND r.priority = {priority}
                           AND r.priority_label IS NOT NULL
                         ORDER BY r.accepted_at LIMIT 1))
                    ON CONFLICT (tenant_id, delivery_id) DO NOTHING
                    """, ct);

        public Task<int> InboxInteractionInsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid itemId, Guid deliveryId, Guid? correlationId,
            Guid subscriberId, string kind, string actionId, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.interactions (tenant_id, id, inbox_item_id, delivery_id, correlation_id, subscriber_id, kind, action_id, at)
                VALUES ({tenantId}, {id}, {itemId}, {deliveryId}, {correlationId}, {subscriberId}, {kind}, {actionId}, {now})
                ON CONFLICT (tenant_id, inbox_item_id, kind, action_id) DO NOTHING
                """, ct);

        public Task<int> InboxItemRestoreAsync(NotificationsDbContext db, Guid tenantId, Guid[] subscriberIds, Guid itemId, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    UPDATE notifications.inbox_items AS i
                    SET group_key = CASE WHEN i.archived_at IS NULL THEN i.group_key ELSE notifications.inbox_group(i.tenant_id, i.type_key) END,
                        archived_at = NULL
                    WHERE i.tenant_id = {tenantId} AND i.subscriber_id = ANY({subscriberIds}) AND i.id = {itemId}
                    """, ct);

        // ---- Correlation
        public Task<int> CorrelationUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid applicationId, string key, string open, DateTimeOffset now,
            CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.correlations (tenant_id, id, application_id, key, state, created_at, last_request_at, updated_at)
                VALUES ({tenantId}, {id}, {applicationId}, {key}, {open}, {now}, {now}, {now})
                ON CONFLICT (tenant_id, application_id, key) DO NOTHING
                """, ct);

        public Task<int> CorrelationEscalationsFenceAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, DateTimeOffset now,
            CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.escalations e
                SET claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = {now}
                WHERE e.tenant_id = {tenantId} AND e.correlation_id = {correlationId} AND e.state = {running}
                """, ct);

        public Task<int> CorrelationEscalationsResumeAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, DateTimeOffset now,
            CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.escalations e
                SET next_at = {now}, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = {now}
                WHERE e.tenant_id = {tenantId} AND e.correlation_id = {correlationId} AND e.state = {running} AND e.held_at IS NOT NULL
                """, ct);

        public Task<int> CorrelationEscalationsStopOnAcknowledgeAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, string stopped,
            string acknowledged, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                        UPDATE notifications.escalations e
                        SET state = {stopped}, stop_reason = {acknowledged}, next_at = NULL, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = {now}
                        FROM notifications.escalation_policies p
                        WHERE e.tenant_id = {tenantId} AND e.correlation_id = {correlationId} AND e.state = {running}
                          AND p.tenant_id = e.tenant_id AND p.id = e.policy_id AND p.stop_on_acknowledge
                        """, ct);

        public Task<int> CorrelationStopRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string[] stillPlanned,
            CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.notification_recipients x
                SET outcome = {cancelled}, next_at = NULL, claimed_by = NULL, lease_until = NULL, version = x.version + 1
                FROM notifications.notifications n
                JOIN notifications.requests r ON r.tenant_id = n.tenant_id AND r.id = n.request_id
                WHERE x.tenant_id = {tenantId} AND n.tenant_id = x.tenant_id AND n.id = x.notification_id AND r.correlation_id = {correlationId}
                  AND (x.outcome = ANY({stillPlanned}) OR x.next_at IS NOT NULL) -- RecipientPlanning: more could still be planned for them
                """, ct);

        public Task<int> CorrelationStopNotificationsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string planning,
            string running, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.notifications n
                SET state = {cancelled}, next_at = NULL, claimed_by = NULL, lease_until = NULL, version = n.version + 1, step_entered_at = NULL, updated_at = {now}
                FROM notifications.requests r
                WHERE n.tenant_id = {tenantId} AND r.tenant_id = n.tenant_id AND r.id = n.request_id AND r.correlation_id = {correlationId}
                  AND n.state IN ({planning}, {running})
                """, ct);

        public Task<int> CorrelationStopDeliveriesAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string pending, string retrying,
            string resolved, string closed, string reason, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.deliveries d
                SET status = {cancelled}, next_at = NULL, completed_at = {now}, last_error = {reason}, version = d.version + 1, failure_check_due = TRUE, tenant_held = FALSE
                WHERE d.tenant_id = {tenantId} AND d.status IN ({pending}, {retrying}) AND (d.lease_until IS NULL OR d.lease_until <= {now})
                  AND EXISTS (SELECT 1 FROM notifications.delivery_items i JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                              WHERE i.tenant_id = d.tenant_id AND i.delivery_id = d.id AND r.correlation_id = {correlationId})
                  -- A digest carrying another request with no correlation, or one still open, goes out: only what is wholly closed is cancelled.
                  AND NOT EXISTS (SELECT 1 FROM notifications.delivery_items i JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                                  LEFT JOIN notifications.correlations c ON c.tenant_id = r.tenant_id AND c.id = r.correlation_id
                                  WHERE i.tenant_id = d.tenant_id AND i.delivery_id = d.id AND r.correlation_id IS DISTINCT FROM {correlationId}
                                    AND (r.correlation_id IS NULL OR c.state NOT IN ({resolved}, {closed})))
                """, ct);

        public Task<int> CorrelationStopEscalationsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, string stopped, string stopReason,
            DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.escalations e
                SET state = {stopped}, stop_reason = {stopReason}, next_at = NULL, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = {now}
                WHERE e.tenant_id = {tenantId} AND e.correlation_id = {correlationId} AND e.state = {running}
                """, ct);

        // ---- Route targets
        public Task<int> RouteTargetsReleaseStaleAsync(NotificationsDbContext db, Guid tenantId, Guid[] targetIds, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                WITH consulted AS (
                    SELECT r.id, r.targets FROM notifications.routes r
                    WHERE r.tenant_id = {tenantId}
                      AND r.id IN (SELECT route_id FROM notifications.route_targets WHERE tenant_id = {tenantId} AND target_id = ANY({targetIds}))
                    FOR SHARE)
                DELETE FROM notifications.route_targets rt
                USING consulted r, notifications.integration_targets t
                WHERE rt.tenant_id = {tenantId} AND rt.target_id = ANY({targetIds}) AND r.id = rt.route_id
                  AND t.tenant_id = rt.tenant_id AND t.id = rt.target_id
                  AND NOT (t.key = ANY(r.targets))
                """, ct);

        // ---- People
        public Task<int> ChatContactPointUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid subscriberId, string channel, string address,
            string addressHash, string keyId, string masked, DateTimeOffset now, string linkedBy, string health, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.contact_points AS c (tenant_id, id, subscriber_id, channel, address, address_hash, key_id, masked, verified_at, verified_by, health, created_at)
                VALUES ({tenantId}, {id}, {subscriberId}, {channel}, {address}, {addressHash}, {keyId}, {masked}, {now}, {linkedBy}, {health}, {now})
                ON CONFLICT (tenant_id, subscriber_id, channel, address_hash)
                DO UPDATE SET verified_at = {now}, verified_by = {linkedBy}, health = {health}, health_reason = NULL, health_changed_at = {now}
                """, ct);

        public Task<int> VerificationAllowanceTakeAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, DateTimeOffset now, DateTimeOffset hourAgo,
            int sendsPerHour, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.subscribers
                SET verification_window_start = CASE WHEN verification_window_start IS NULL OR verification_window_start <= {hourAgo} THEN {now} ELSE verification_window_start END,
                    verifications_in_window = CASE WHEN verification_window_start IS NULL OR verification_window_start <= {hourAgo} THEN 1 ELSE verifications_in_window + 1 END
                WHERE tenant_id = {tenantId} AND id = {subscriberId}
                  AND (verification_window_start IS NULL OR verification_window_start <= {hourAgo} OR verifications_in_window < {sendsPerHour})
                """, ct);

        public Task<int> VerificationAllowanceGiveBackAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, DateTimeOffset since, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.subscribers SET verifications_in_window = verifications_in_window - 1
                WHERE tenant_id = {tenantId} AND id = {subscriberId} AND verifications_in_window > 0
                  AND verification_window_start > {since}
                """, ct);

        public Task<int> VerificationCodeUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid contactPointId, string codeHash, DateTimeOffset now,
            DateTimeOffset expires, DateTimeOffset resendBefore, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    INSERT INTO notifications.contact_verifications AS v (tenant_id, contact_point_id, code_hash, sent_at, expires_at, tries)
                    VALUES ({tenantId}, {contactPointId}, {codeHash}, {now}, {expires}, 0)
                    ON CONFLICT (tenant_id, contact_point_id) DO UPDATE SET code_hash = excluded.code_hash, sent_at = excluded.sent_at,
                        expires_at = excluded.expires_at, tries = 0
                    WHERE v.sent_at <= {resendBefore}
                    """, ct);

        public Task<int> ApplicationTenantLinkAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.application_tenants (application_id, tenant_id, linked_at) VALUES ({applicationId}, {tenantId}, {linkedAt})
                ON CONFLICT DO NOTHING
                """, ct);

        public Task<int> ApplicationEnsureAsync(NotificationsDbContext db, Guid id, string key, string name, string clientId, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.applications (id, key, name, client_id, broker_user, enabled, created_at, updated_at)
                VALUES ({id}, {key}, {name}, {clientId}, NULL, TRUE, {now}, {now})
                ON CONFLICT DO NOTHING
                """, ct);

        public Task<int> ApplicationRenameAsync(NotificationsDbContext db, string key, string clientId, string name, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                UPDATE notifications.applications SET name = {name}, updated_at = {now}
                WHERE key = {key} AND client_id = {clientId} AND name <> {name}
                """, ct);

        public Task<int> EmbeddedApplicationTenantLinkAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.application_tenants (application_id, tenant_id, linked_at)
                VALUES ({applicationId}, {tenantId}, {linkedAt})
                ON CONFLICT DO NOTHING
                """, ct);

        public async Task<List<RegisteredRow>> DeviceRegisterAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid subscriberId, string platform, string appId,
            string token, string tokenHash, string keyId, string? locale, DateTimeOffset now, CancellationToken ct)
            => await db.Database.SqlQuery<RegisteredRow>($"""
                INSERT INTO notifications.device_registrations AS d (tenant_id, id, subscriber_id, platform, app_id, token, token_hash, key_id, locale, created_at, last_seen_at)
                VALUES ({tenantId}, {id}, {subscriberId}, {platform}, {appId}, {token}, {tokenHash}, {keyId}, {locale}, {now}, {now})
                ON CONFLICT (tenant_id, platform, app_id, token_hash) DO UPDATE
                    SET subscriber_id = excluded.subscriber_id, token = excluded.token, key_id = excluded.key_id,
                        locale = COALESCE(excluded.locale, d.locale), -- a refresh without one keeps the one it had
                        last_seen_at = excluded.last_seen_at
                RETURNING d.id, d.created_at, d.locale
                """).ToListAsync(ct);

        public Task<int> DevicePruneAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, int keep, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                DELETE FROM notifications.device_registrations
                WHERE tenant_id = {tenantId} AND id IN (
                    SELECT id FROM notifications.device_registrations WHERE tenant_id = {tenantId} AND subscriber_id = {subscriberId}
                    ORDER BY last_seen_at DESC, id DESC OFFSET {keep})
                """, ct);

        public Task<int> DeviceSweepAsync(NotificationsDbContext db, DateTimeOffset unseen, int batch, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    DELETE FROM notifications.device_registrations
                    WHERE (tenant_id, id) IN (SELECT tenant_id, id FROM notifications.device_registrations WHERE last_seen_at < {unseen} LIMIT {batch})
                    """, ct);

        public Task<int> SubscriberRolesRecordAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, string[] roles, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    WITH gone AS (
                        DELETE FROM notifications.subscriber_roles
                        WHERE tenant_id = {tenantId} AND subscriber_id = {subscriberId} AND NOT (role = ANY({roles}::text[]))
                    )
                    INSERT INTO notifications.subscriber_roles (tenant_id, subscriber_id, role, seen_at)
                    SELECT {tenantId}, {subscriberId}, r.role, {now} FROM unnest({roles}::text[]) WITH ORDINALITY AS r(role, n) ORDER BY r.n
                    ON CONFLICT (tenant_id, subscriber_id, role) DO UPDATE SET seen_at = excluded.seen_at
                    """, ct);

        // ---- Planning
        public Task<int> ResolverDisableAsync(NotificationsDbContext db, Guid tenantId, string key, string managedBy, string definitionHash, DateTimeOffset now,
            CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    UPDATE notifications.recipient_resolvers
                    SET enabled = FALSE, definition_hash = {definitionHash}, updated_at = {now}
                    WHERE tenant_id = {tenantId} AND key = {key} AND kind = {key} AND managed_by = {managedBy} AND enabled
                    """, ct);

        public Task<int> ResolverEnsureAsync(NotificationsDbContext db, Guid tenantId, Guid id, string key, string[] handles, string settings, bool enabled,
            string managedBy, string definitionHash, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.recipient_resolvers AS c (tenant_id, id, key, kind, handles, settings, secret_ref, enabled, managed_by, definition_hash, updated_at)
                VALUES ({tenantId}, {id}, {key}, {key}, {handles}, {settings}::jsonb, NULL, {enabled}, {managedBy}, {definitionHash}, {now})
                ON CONFLICT (tenant_id, key) DO UPDATE
                    SET enabled = excluded.enabled, handles = excluded.handles, managed_by = excluded.managed_by, definition_hash = excluded.definition_hash,
                        updated_at = excluded.updated_at
                    WHERE c.kind = excluded.kind
                      AND (c.enabled, c.handles, c.managed_by, c.definition_hash) IS DISTINCT FROM (excluded.enabled, excluded.handles, excluded.managed_by, excluded.definition_hash)
                """, ct);

        public Task<int> SubscribersUpsertAsync(NotificationsDbContext db, Guid tenantId, DateTimeOffset now, Guid[] ids, string[] sources, string[] externalIds,
            string?[] names, string?[] locales, string?[] timeZones, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.subscribers AS s (tenant_id, id, source, external_id, name, locale, time_zone, created_at, version)
                SELECT {tenantId}, u.id, u.source, u.external_id, u.name, u.locale, u.time_zone, {now}, 0
                FROM unnest({ids}::uuid[], {sources}::text[], {externalIds}::text[], {names}::text[], {locales}::text[], {timeZones}::text[])
                    AS u(id, source, external_id, name, locale, time_zone)
                ON CONFLICT (tenant_id, source, external_id) DO UPDATE
                    SET name = COALESCE(excluded.name, s.name), locale = COALESCE(excluded.locale, s.locale),
                        time_zone = COALESCE(excluded.time_zone, s.time_zone)
                    WHERE (excluded.name IS NOT NULL AND excluded.name IS DISTINCT FROM s.name)
                       OR (excluded.locale IS NOT NULL AND excluded.locale IS DISTINCT FROM s.locale)
                       OR (excluded.time_zone IS NOT NULL AND excluded.time_zone IS DISTINCT FROM s.time_zone)
                """, ct);

        public Task<int> ContactPointsStoreAsync(NotificationsDbContext db, Guid tenantId, string keyId, DateTimeOffset now, string health, Guid[] ids,
            Guid[] subscriberIds, string[] channels, string[] addresses, string[] addressHashes, bool[] verified, string[] sources, string[] masks,
            int maxPerPerson, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.contact_points AS c (tenant_id, id, subscriber_id, channel, address, address_hash, key_id, masked, verified_at, verified_by, health, created_at)
                SELECT {tenantId}, u.id, u.subscriber_id, u.channel, u.address, u.address_hash, {keyId}, u.masked,
                    CASE WHEN u.verified THEN {now} END, CASE WHEN u.verified THEN u.source END, {health}, {now}
                FROM (
                    -- Each new address ranked among the person's new ones only: those they have already count once, in count(*) below.
                    SELECT k.*, row_number() OVER (PARTITION BY k.subscriber_id, k.known ORDER BY k.channel, k.address_hash) AS n
                    FROM (
                        SELECT u.*, EXISTS (SELECT 1 FROM notifications.contact_points e WHERE e.tenant_id = {tenantId} AND e.subscriber_id = u.subscriber_id
                            AND e.channel = u.channel AND e.address_hash = u.address_hash) AS known
                        FROM unnest({ids}::uuid[], {subscriberIds}::uuid[], {channels}::text[], {addresses}::text[], {addressHashes}::text[], {verified}::boolean[], {sources}::text[], {masks}::text[])
                            AS u(id, subscriber_id, channel, address, address_hash, verified, source, masked)) AS k) AS u
                -- One the person has already is updated; a new one only while the person stays within the limit in all, counting the new ones
                -- before it in this statement, so a source can't grow a person's list plan after plan.
                WHERE u.known
                   OR (SELECT count(*) FROM notifications.contact_points e WHERE e.tenant_id = {tenantId} AND e.subscriber_id = u.subscriber_id) + u.n
                        <= {maxPerPerson}
                ON CONFLICT (tenant_id, subscriber_id, channel, address_hash) DO UPDATE
                    SET verified_at = excluded.verified_at, verified_by = excluded.verified_by
                    WHERE c.verified_at IS NULL AND excluded.verified_at IS NOT NULL
                """, ct);

        // ---- Storms
        public async Task<int> StormMinuteCountAsync(NotificationsDbContext db, Guid tenantId, string route, DateTimeOffset minute, int n, CancellationToken ct)
            // Not composed (no SingleAsync): an INSERT … RETURNING can't sit in the subquery EF would wrap it in.
            => (await db.Database.SqlQuery<int>($"""
                    INSERT INTO notifications.route_minutes AS m (tenant_id, route_key, minute, count) VALUES ({tenantId}, {route}, {minute}, {n})
                    ON CONFLICT (tenant_id, route_key, minute) DO UPDATE SET count = m.count + EXCLUDED.count
                    RETURNING count AS "Value"
                    """).ToListAsync(ct)).Single();

        public Task<int> StormStartAsync(NotificationsDbContext db, Guid tenantId, Guid id, string route, DateTimeOffset now, int peak, int digested, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                    INSERT INTO notifications.storms (tenant_id, id, route_key, started_at, last_high_at, peak, digested)
                    VALUES ({tenantId}, {id}, {route}, {now}, {now}, {peak}, {digested})
                    ON CONFLICT (tenant_id, route_key) WHERE ended_at IS NULL DO NOTHING
                    """, ct);

        // ---- Workflow
        public Task<int> WorkflowThrottleEntryInsertAsync(NotificationsDbContext db, Guid tenantId, Guid notificationId, int step, string typeKey, string key,
            DateTimeOffset windowStart, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.throttle_entries (tenant_id, notification_id, step, type_key, key, window_start)
                VALUES ({tenantId}, {notificationId}, {step}, {typeKey}, {key}, {windowStart})
                """, ct);

        public Task<int> WorkflowDigestInsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, string typeKey, string by, string key, string open,
            DateTimeOffset now, DateTimeOffset closes, bool dryRun, CancellationToken ct)
            => db.Database.ExecuteSqlAsync($"""
                        INSERT INTO notifications.digests (tenant_id, id, type_key, "by", key, state, opens_at, closes_at, members, version, next_at, step_failures, dry_run)
                        VALUES ({tenantId}, {id}, {typeKey}, {by}, {key}, {open}, {now}, {closes}, 0, 0, {closes}, 0, {dryRun})
                        """, ct);

        public Task<int> DigestCloseAsync(NotificationsDbContext db, Guid tenantId, Guid id, int version, string closed, string open, DateTimeOffset now, CancellationToken ct)
            => db.Database.ExecuteSqlAsync(
                $"UPDATE notifications.digests SET state = {closed}, closed_at = {now} WHERE tenant_id = {tenantId} AND id = {id} AND state = {open} AND version = {version}", ct);

        public int DigestClose(NotificationsDbContext db, Guid tenantId, Guid id, int version, string closed, string open, DateTimeOffset now)
            => db.Database.ExecuteSql(
                $"UPDATE notifications.digests SET state = {closed}, closed_at = {now} WHERE tenant_id = {tenantId} AND id = {id} AND state = {open} AND version = {version}");

        // ---- Failure events
        public Task<List<MarkedRow>> FailureEventMarkedDeliveriesAsync(NotificationsDbContext db, Guid after, int batch, CancellationToken ct)
            => db.Database.SqlQuery<MarkedRow>($"""
                SELECT tenant_id, id FROM notifications.deliveries WHERE failure_check_due AND id > {after}
                ORDER BY id LIMIT {batch} FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct);

        public Task<List<LockedRecipient>> FailureEventLockRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid[] recipientIds, CancellationToken ct)
            => db.Database.SqlQuery<LockedRecipient>($"""
                    SELECT tenant_id, id, failure_raised_at, outcome, next_at FROM notifications.notification_recipients
                    WHERE tenant_id = {tenantId} AND id = ANY({recipientIds}) ORDER BY id FOR UPDATE SKIP LOCKED
                    """).ToListAsync(ct);

        public Task<List<LockedRecipient>> FailureEventDueRecipientsAsync(NotificationsDbContext db, string settledPredicate, int batch, CancellationToken ct)
            => db.Database.SqlQueryRaw<LockedRecipient>($"""
                SELECT tenant_id, id, failure_raised_at, outcome, next_at FROM notifications.notification_recipients
                WHERE failure_check_due AND {settledPredicate}
                ORDER BY id LIMIT {batch} FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct);

        // ---- Producer events
        public Task<List<ProducerEvent>> ProducerEventsLockBatchAsync(NotificationsDbContext db, int batch, CancellationToken ct)
            => db.ProducerEvents.FromSqlRaw(
                    $"SELECT * FROM notifications.producer_events ORDER BY created_at, id LIMIT {batch} FOR UPDATE SKIP LOCKED")
                .AsNoTracking().ToListAsync(ct);

        // ---- Retry
        public Task<List<Guid>> RetryLockDeliveriesAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct)
            => db.Database.SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM notifications.deliveries WHERE tenant_id = {tenantId} AND id = ANY({deliveryIds}) ORDER BY id FOR UPDATE
                """).ToListAsync(ct);

        public Task RetryLockRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct)
            => db.Database.SqlQuery<Guid>($"""
                SELECT r.id AS "Value" FROM notifications.notification_recipients r
                WHERE r.tenant_id = {tenantId} AND r.id IN (SELECT i.recipient_id FROM notifications.delivery_items i WHERE i.tenant_id = {tenantId} AND i.delivery_id = ANY({deliveryIds}))
                ORDER BY r.id FOR UPDATE
                """).ToListAsync(ct);

        public Task RetryLockRequestsAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct)
            => db.Database.SqlQuery<Guid>($"""
                SELECT q.id AS "Value" FROM notifications.requests q
                WHERE q.tenant_id = {tenantId} AND q.id IN (SELECT i.request_id FROM notifications.delivery_items i WHERE i.tenant_id = {tenantId} AND i.delivery_id = ANY({deliveryIds}))
                ORDER BY q.id FOR SHARE
                """).ToListAsync(ct);

        // ---- Retention
        public Task RetentionLockRequestAsync(NotificationsDbContext db, Guid tenantId, Guid requestId, CancellationToken ct)
            => db.Database.SqlQuery<Guid>($"""
                        SELECT id AS "Value" FROM notifications.requests WHERE tenant_id = {tenantId} AND id = {requestId} FOR UPDATE
                        """).ToListAsync(ct);
    }
}
