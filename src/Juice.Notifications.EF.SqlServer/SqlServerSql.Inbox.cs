using System.Text.Json;
using Juice.Notifications.Data.Dialect;
using Microsoft.Data.SqlClient;

namespace Juice.Notifications.Data.SqlServer
{
    public sealed partial class SqlServerSql
    {
        // ---------------------------------------------------------------- inbox

        public Task<int> InboxIntegrationEnsureAsync(NotificationsDbContext db, Guid tenantId, Guid id, string key, string channel, string kind, string settings,
            string managedBy, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, InsertUnless("integrations",
                "tenant_id, id, [key], channel, kind, settings, secret_ref, priority, enabled, managed_by, definition_hash, updated_at",
                "@tenant, @id, @key, @channel, @kind, @settings, NULL, 0, 1, @managed_by, @kind, @now",
                "tenant_id = @tenant AND [key] = @key"),
                [Id("tenant", tenantId), Id("id", id), Text("key", key), Text("channel", channel), Text("kind", kind), Max("settings", settings),
                    Text("managed_by", managedBy), Time("now", now)], ct);

        public Task<int> InboxGroupsSeedAsync(NotificationsDbContext db, Guid tenantId, DateTimeOffset now, Guid[] ids, string[] keys, string[] names, int[] positions,
            CancellationToken ct)
        {
            var rows = JsonSerializer.Serialize(ids.Select((_, i) => new { id = SqlServerIds.Hex(ids[i]), key = keys[i], name = names[i], position = positions[i] }));
            return ExecuteAsync(db, $"""
                INSERT INTO notifications.display_groups (tenant_id, id, [key], name, position, built_in, updated_at)
                SELECT @tenant, CONVERT(binary(16), u.id, 2), u.[key], u.name, u.position, 1, @now
                FROM OPENJSON(@rows) WITH (id varchar(32) '$.id', [key] nvarchar(63) {Cs} '$.key', name nvarchar(100) {Cs} '$.name', position int '$.position') AS u
                WHERE NOT EXISTS (SELECT 1 FROM notifications.display_groups g WITH (UPDLOCK, HOLDLOCK) WHERE g.tenant_id = @tenant AND g.[key] = u.[key]);
                """, [Id("tenant", tenantId), Time("now", now), Max("rows", rows)], ct);
        }

        public async Task<string> InboxGroupForAsync(NotificationsDbContext db, Guid tenantId, string typeKey, CancellationToken ct)
            => (await QueryAsync(db, "SELECT notifications.inbox_group(@tenant, @type);", [Id("tenant", tenantId), Text("type", typeKey)], r => r.GetString(0), ct)).Single();

        public async Task<GroupPlace> InboxPlaceAsync(NotificationsDbContext db, Guid tenantId, string typeKey, CancellationToken ct)
            => (await QueryAsync(db, """
                SELECT notifications.inbox_group(@tenant, @type),
                       CAST(CASE WHEN EXISTS (SELECT 1 FROM notifications.type_display_groups t WHERE t.tenant_id = @tenant AND t.type_key = @type) THEN 1 ELSE 0 END AS bit);
                """, [Id("tenant", tenantId), Text("type", typeKey)], r => new GroupPlace { Group = r.GetString(0), Chosen = r.GetBoolean(1) }, ct)).Single();

        public Task<int> InboxRehomeAsync(NotificationsDbContext db, Guid tenantId, string? groupKey, string? typeKey, CancellationToken ct)
            => ExecuteAsync(db, $"""
                UPDATE i SET group_key = notifications.inbox_group(i.tenant_id, i.type_key)
                FROM notifications.inbox_items AS i
                WHERE i.tenant_id = @tenant AND i.archived_at IS NULL
                  AND (@group IS NULL OR i.group_key = @group) AND (@type IS NULL OR i.type_key = @type)
                  AND i.group_key IS DISTINCT FROM notifications.inbox_group(i.tenant_id, i.type_key) {Cs};
                """, [Id("tenant", tenantId), Text("group", groupKey), Text("type", typeKey)], ct);

        public Task<int> InboxItemInsertAsync(NotificationsDbContext db, Guid tenantId, Guid itemId, Guid subscriberId, Guid deliveryId, string type, string title,
            string body, string? url, string? actions, bool actionable, string priority, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, InsertUnless("inbox_items",
                "tenant_id, id, subscriber_id, delivery_id, type_key, group_key, title, body, url, actions, actionable, priority, created_at, read_at, archived_at, correlation_id, priority_label",
                """
                @tenant, @item, @subscriber, @delivery, @type, notifications.inbox_group(@tenant, @type), @title, @body, @url, @actions, @actionable, @priority, @now, NULL, NULL,
                    (SELECT TOP (1) r.correlation_id FROM notifications.delivery_items i
                     JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                     WHERE i.tenant_id = @tenant AND i.delivery_id = @delivery),
                    -- The sender's word for the item's priority: from a request of that priority, so it never names another.
                    (SELECT TOP (1) r.priority_label FROM notifications.delivery_items i
                     JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                     WHERE i.tenant_id = @tenant AND i.delivery_id = @delivery AND r.priority = @priority
                       AND r.priority_label IS NOT NULL
                     ORDER BY r.accepted_at)
                """,
                "tenant_id = @tenant AND delivery_id = @delivery"),
                [Id("tenant", tenantId), Id("item", itemId), Id("subscriber", subscriberId), Id("delivery", deliveryId), Text("type", type), Text("title", title),
                    Text("body", body), Text("url", url), Max("actions", actions), Bit("actionable", actionable), Text("priority", priority), Time("now", now)], ct);

        public Task<int> InboxInteractionInsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid itemId, Guid deliveryId, Guid? correlationId,
            Guid subscriberId, string kind, string actionId, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, InsertUnless("interactions",
                "tenant_id, id, inbox_item_id, delivery_id, correlation_id, subscriber_id, kind, action_id, [at]",
                "@tenant, @id, @item, @delivery, @correlation, @subscriber, @kind, @action, @now",
                "tenant_id = @tenant AND inbox_item_id = @item AND kind = @kind AND action_id = @action"),
                [Id("tenant", tenantId), Id("id", id), Id("item", itemId), Id("delivery", deliveryId), Id("correlation", correlationId), Id("subscriber", subscriberId),
                    Text("kind", kind), Text("action", actionId), Time("now", now)], ct);

        public Task<int> InboxItemRestoreAsync(NotificationsDbContext db, Guid tenantId, Guid[] subscriberIds, Guid itemId, CancellationToken ct)
            => ExecuteAsync(db, $"""
                UPDATE i
                SET group_key = CASE WHEN i.archived_at IS NULL THEN i.group_key ELSE notifications.inbox_group(i.tenant_id, i.type_key) END,
                    archived_at = NULL
                FROM notifications.inbox_items AS i
                WHERE i.tenant_id = @tenant AND i.subscriber_id IN ({IdSet("@subscribers")}) AND i.id = @item;
                """, [Id("tenant", tenantId), Ids("subscribers", subscriberIds), Id("item", itemId)], ct);

        // ---------------------------------------------------------------- correlations

        public Task<int> CorrelationUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid applicationId, string key, string open, DateTimeOffset now,
            CancellationToken ct)
            => ExecuteAsync(db, InsertUnless("correlations",
                "tenant_id, id, application_id, [key], state, created_at, last_request_at, updated_at",
                "@tenant, @id, @application, @key, @open, @now, @now, @now",
                "tenant_id = @tenant AND application_id = @application AND [key] = @key"),
                [Id("tenant", tenantId), Id("id", id), Id("application", applicationId), Text("key", key), Text("open", open), Time("now", now)], ct);

        public Task<int> CorrelationEscalationsFenceAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, DateTimeOffset now,
            CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE e SET claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @now
                FROM notifications.escalations e
                WHERE e.tenant_id = @tenant AND e.correlation_id = @correlation AND e.state = @running;
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("running", running), Time("now", now)], ct);

        public Task<int> CorrelationEscalationsResumeAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, DateTimeOffset now,
            CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE e SET next_at = @now, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @now
                FROM notifications.escalations e
                WHERE e.tenant_id = @tenant AND e.correlation_id = @correlation AND e.state = @running AND e.held_at IS NOT NULL;
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("running", running), Time("now", now)], ct);

        public Task<int> CorrelationEscalationsStopOnAcknowledgeAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, string stopped,
            string acknowledged, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE e
                SET state = @stopped, stop_reason = @acknowledged, next_at = NULL, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @now
                FROM notifications.escalations e
                JOIN notifications.escalation_policies p ON p.tenant_id = e.tenant_id AND p.id = e.policy_id
                WHERE e.tenant_id = @tenant AND e.correlation_id = @correlation AND e.state = @running AND p.stop_on_acknowledge = 1;
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("running", running), Text("stopped", stopped), Text("acknowledged", acknowledged),
                    Time("now", now)], ct);

        public Task<int> CorrelationStopRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string[] stillPlanned,
            CancellationToken ct)
            => ExecuteAsync(db, $"""
                UPDATE x
                SET outcome = @cancelled, next_at = NULL, claimed_by = NULL, lease_until = NULL, version = x.version + 1
                FROM notifications.notification_recipients x
                JOIN notifications.notifications n ON n.tenant_id = x.tenant_id AND n.id = x.notification_id
                JOIN notifications.requests r ON r.tenant_id = n.tenant_id AND r.id = n.request_id
                WHERE x.tenant_id = @tenant AND r.correlation_id = @correlation
                  AND (x.outcome IN ({StringSet("@still")}) OR x.next_at IS NOT NULL); -- RecipientPlanning: more could still be planned for them
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("cancelled", cancelled), Strings("still", stillPlanned)], ct);

        public Task<int> CorrelationStopNotificationsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string planning,
            string running, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE n
                SET state = @cancelled, next_at = NULL, claimed_by = NULL, lease_until = NULL, version = n.version + 1, step_entered_at = NULL, updated_at = @now
                FROM notifications.notifications n
                JOIN notifications.requests r ON r.tenant_id = n.tenant_id AND r.id = n.request_id
                WHERE n.tenant_id = @tenant AND r.correlation_id = @correlation AND n.state IN (@planning, @running);
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("cancelled", cancelled), Text("planning", planning), Text("running", running),
                    Time("now", now)], ct);

        public Task<int> CorrelationStopDeliveriesAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string pending, string retrying,
            string resolved, string closed, string reason, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE d
                SET status = @cancelled, next_at = NULL, completed_at = @now, last_error = @reason, version = d.version + 1, failure_check_due = 1, tenant_held = 0
                FROM notifications.deliveries d
                WHERE d.tenant_id = @tenant AND d.status IN (@pending, @retrying) AND (d.lease_until IS NULL OR d.lease_until <= @now)
                  AND EXISTS (SELECT 1 FROM notifications.delivery_items i JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                              WHERE i.tenant_id = d.tenant_id AND i.delivery_id = d.id AND r.correlation_id = @correlation)
                  -- A digest carrying another request with no correlation, or one still open, goes out: only what is wholly closed is cancelled.
                  AND NOT EXISTS (SELECT 1 FROM notifications.delivery_items i JOIN notifications.requests r ON r.tenant_id = i.tenant_id AND r.id = i.request_id
                                  LEFT JOIN notifications.correlations c ON c.tenant_id = r.tenant_id AND c.id = r.correlation_id
                                  WHERE i.tenant_id = d.tenant_id AND i.delivery_id = d.id AND r.correlation_id IS DISTINCT FROM @correlation
                                    AND (r.correlation_id IS NULL OR c.state NOT IN (@resolved, @closed)));
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("cancelled", cancelled), Text("pending", pending), Text("retrying", retrying),
                    Text("resolved", resolved), Text("closed", closed), Text("reason", reason), Time("now", now)], ct);

        public Task<int> CorrelationStopEscalationsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, string stopped, string stopReason,
            DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE e
                SET state = @stopped, stop_reason = @reason, next_at = NULL, held_at = NULL, claimed_by = NULL, lease_until = NULL, version = e.version + 1, updated_at = @now
                FROM notifications.escalations e
                WHERE e.tenant_id = @tenant AND e.correlation_id = @correlation AND e.state = @running;
                """, [Id("tenant", tenantId), Id("correlation", correlationId), Text("running", running), Text("stopped", stopped), Text("reason", stopReason),
                    Time("now", now)], ct);

        // ---------------------------------------------------------------- route targets

        public Task<int> RouteTargetsReleaseStaleAsync(NotificationsDbContext db, Guid tenantId, Guid[] targetIds, CancellationToken ct)
            => targetIds.Length == 0 ? Task.FromResult(0) : ExecuteAsync(db, $"""
                -- The routes read are locked (REPEATABLEREAD holds their shared locks): a Put naming the target again at the same moment holds its
                -- route's row, so this waits for it and reads the targets it committed.
                DELETE rt
                FROM notifications.route_targets rt
                JOIN notifications.routes r WITH (REPEATABLEREAD, ROWLOCK) ON r.tenant_id = rt.tenant_id AND r.id = rt.route_id
                JOIN notifications.integration_targets t ON t.tenant_id = rt.tenant_id AND t.id = rt.target_id
                WHERE rt.tenant_id = @tenant AND rt.target_id IN ({IdSet("@targets")})
                  AND NOT EXISTS (SELECT 1 FROM OPENJSON(r.targets) AS named WHERE named.value {Cs} = t.[key]);
                """, [Id("tenant", tenantId), Ids("targets", targetIds)], ct);
    }
}
