using System.Text.Json;
using Juice.Notifications.Data.Dialect;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.SqlServer
{
    public sealed partial class SqlServerSql
    {
        // ---------------------------------------------------------------- people

        public Task<int> ChatContactPointUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid subscriberId, string channel, string address,
            string addressHash, string keyId, string masked, DateTimeOffset now, string linkedBy, string health, CancellationToken ct)
            => ExecuteAsync(db, """
                MERGE notifications.contact_points WITH (HOLDLOCK) AS c
                USING (SELECT @tenant AS tenant_id, @subscriber AS subscriber_id, @channel AS channel, @hash AS address_hash) AS s
                ON c.tenant_id = s.tenant_id AND c.subscriber_id = s.subscriber_id AND c.channel = s.channel AND c.address_hash = s.address_hash
                WHEN MATCHED THEN
                    UPDATE SET verified_at = @now, verified_by = @linked_by, health = @health, health_reason = NULL, health_changed_at = @now
                WHEN NOT MATCHED THEN
                    INSERT (tenant_id, id, subscriber_id, channel, address, address_hash, key_id, masked, verified_at, verified_by, health, created_at)
                    VALUES (@tenant, @id, @subscriber, @channel, @address, @hash, @key_id, @masked, @now, @linked_by, @health, @now);
                """, [Id("tenant", tenantId), Id("id", id), Id("subscriber", subscriberId), Text("channel", channel), Text("address", address), Text("hash", addressHash),
                    Text("key_id", keyId), Text("masked", masked), Time("now", now), Text("linked_by", linkedBy), Text("health", health)], ct);

        public Task<int> VerificationAllowanceTakeAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, DateTimeOffset now, DateTimeOffset hourAgo,
            int sendsPerHour, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE notifications.subscribers
                SET verification_window_start = CASE WHEN verification_window_start IS NULL OR verification_window_start <= @hour_ago THEN @now ELSE verification_window_start END,
                    verifications_in_window = CASE WHEN verification_window_start IS NULL OR verification_window_start <= @hour_ago THEN 1 ELSE verifications_in_window + 1 END
                WHERE tenant_id = @tenant AND id = @subscriber
                  AND (verification_window_start IS NULL OR verification_window_start <= @hour_ago OR verifications_in_window < @sends);
                """, [Id("tenant", tenantId), Id("subscriber", subscriberId), Time("now", now), Time("hour_ago", hourAgo), Int("sends", sendsPerHour)], ct);

        public Task<int> VerificationAllowanceGiveBackAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, DateTimeOffset since, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE notifications.subscribers SET verifications_in_window = verifications_in_window - 1
                WHERE tenant_id = @tenant AND id = @subscriber AND verifications_in_window > 0 AND verification_window_start > @since;
                """, [Id("tenant", tenantId), Id("subscriber", subscriberId), Time("since", since)], ct);

        public Task<int> VerificationCodeUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid contactPointId, string codeHash, DateTimeOffset now,
            DateTimeOffset expires, DateTimeOffset resendBefore, CancellationToken ct)
            => ExecuteAsync(db, """
                MERGE notifications.contact_verifications WITH (HOLDLOCK) AS v
                USING (SELECT @tenant AS tenant_id, @point AS contact_point_id) AS s ON v.tenant_id = s.tenant_id AND v.contact_point_id = s.contact_point_id
                WHEN MATCHED AND v.sent_at <= @resend_before THEN
                    UPDATE SET code_hash = @hash, sent_at = @now, expires_at = @expires, tries = 0
                WHEN NOT MATCHED THEN
                    INSERT (tenant_id, contact_point_id, code_hash, sent_at, expires_at, tries) VALUES (@tenant, @point, @hash, @now, @expires, 0);
                """, [Id("tenant", tenantId), Id("point", contactPointId), Text("hash", codeHash), Time("now", now), Time("expires", expires),
                    Time("resend_before", resendBefore)], ct);

        public Task<int> ApplicationTenantLinkAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct)
            => LinkApplicationAsync(db, applicationId, tenantId, linkedAt, ct);

        public Task<int> EmbeddedApplicationTenantLinkAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct)
            => LinkApplicationAsync(db, applicationId, tenantId, linkedAt, ct);

        private static Task<int> LinkApplicationAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct)
            => ExecuteAsync(db, InsertUnless("application_tenants", "application_id, tenant_id, linked_at", "@application, @tenant, @linked_at",
                "application_id = @application AND tenant_id = @tenant"),
                [Id("application", applicationId), Id("tenant", tenantId), Time("linked_at", linkedAt)], ct);

        public Task<int> ApplicationEnsureAsync(NotificationsDbContext db, Guid id, string key, string name, string clientId, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, InsertUnless("applications", "id, [key], name, client_id, broker_user, enabled, created_at, updated_at",
                "@id, @key, @name, @client_id, NULL, 1, @now, @now",
                "[key] = @key OR client_id = @client_id"),
                [Id("id", id), Text("key", key), Text("name", name), Text("client_id", clientId), Time("now", now)], ct);

        public Task<int> ApplicationRenameAsync(NotificationsDbContext db, string key, string clientId, string name, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE notifications.applications SET name = @name, updated_at = @now
                WHERE [key] = @key AND client_id = @client_id AND name <> @name;
                """, [Text("key", key), Text("client_id", clientId), Text("name", name), Time("now", now)], ct);

        public Task<List<RegisteredRow>> DeviceRegisterAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid subscriberId, string platform, string appId,
            string token, string tokenHash, string keyId, string? locale, DateTimeOffset now, CancellationToken ct)
            => QueryAsync(db, """
                -- One statement: two registrations of one token at once end as one row, with whoever wrote last.
                MERGE notifications.device_registrations WITH (HOLDLOCK) AS d
                USING (SELECT @tenant AS tenant_id, @platform AS platform, @app AS app_id, @token_hash AS token_hash) AS s
                ON d.tenant_id = s.tenant_id AND d.platform = s.platform AND d.app_id = s.app_id AND d.token_hash = s.token_hash
                WHEN MATCHED THEN
                    UPDATE SET subscriber_id = @subscriber, token = @token, key_id = @key_id,
                        locale = COALESCE(@locale, d.locale), -- a refresh without one keeps the one it had
                        last_seen_at = @now
                WHEN NOT MATCHED THEN
                    INSERT (tenant_id, id, subscriber_id, platform, app_id, token, token_hash, key_id, locale, created_at, last_seen_at)
                    VALUES (@tenant, @id, @subscriber, @platform, @app, @token, @token_hash, @key_id, @locale, @now, @now)
                OUTPUT inserted.id, inserted.created_at, inserted.locale;
                """, [Id("tenant", tenantId), Id("id", id), Id("subscriber", subscriberId), Text("platform", platform), Text("app", appId), Text("token", token),
                    Text("token_hash", tokenHash), Text("key_id", keyId), Text("locale", locale), Time("now", now)],
                r => new RegisteredRow(ReadId(r, 0), r.GetFieldValue<DateTimeOffset>(1), r.IsDBNull(2) ? null : r.GetString(2)), ct);

        public Task<int> DevicePruneAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, int keep, CancellationToken ct)
            => ExecuteAsync(db, """
                DELETE FROM notifications.device_registrations
                WHERE tenant_id = @tenant AND id IN (
                    SELECT id FROM notifications.device_registrations WHERE tenant_id = @tenant AND subscriber_id = @subscriber
                    ORDER BY last_seen_at DESC, id DESC OFFSET @keep ROWS);
                """, [Id("tenant", tenantId), Id("subscriber", subscriberId), Int("keep", keep)], ct);

        public Task<int> DeviceSweepAsync(NotificationsDbContext db, DateTimeOffset unseen, int batch, CancellationToken ct)
            => ExecuteAsync(db, """
                WITH batch AS (SELECT TOP (@batch) * FROM notifications.device_registrations WHERE last_seen_at < @unseen)
                DELETE FROM batch;
                """, [Time("unseen", unseen), Int("batch", batch)], ct);

        public async Task<int> SubscriberRolesRecordAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, string[] roles, DateTimeOffset now, CancellationToken ct)
        {
            // One unit, so no one sees the roles half changed: the caller's transaction, or one of its own.
            await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
            await ExecuteAsync(db, $"""
                DELETE FROM notifications.subscriber_roles
                WHERE tenant_id = @tenant AND subscriber_id = @subscriber AND [role] NOT IN ({StringSet("@roles")});
                """, [Id("tenant", tenantId), Id("subscriber", subscriberId), Strings("roles", roles)], ct);
            // In the order the caller gives (key order), so two sign-ins of the same person take their rows in the same order.
            var written = await ExecuteAsync(db, $"""
                MERGE notifications.subscriber_roles WITH (HOLDLOCK) AS r
                USING (SELECT @tenant AS tenant_id, @subscriber AS subscriber_id, j.value {Cs} AS [role] FROM OPENJSON(@roles) AS j) AS s
                ON r.tenant_id = s.tenant_id AND r.subscriber_id = s.subscriber_id AND r.[role] = s.[role]
                WHEN MATCHED THEN UPDATE SET seen_at = @now
                WHEN NOT MATCHED THEN INSERT (tenant_id, subscriber_id, [role], seen_at) VALUES (s.tenant_id, s.subscriber_id, s.[role], @now);
                """, [Id("tenant", tenantId), Id("subscriber", subscriberId), Strings("roles", roles), Time("now", now)], ct);
            if (own is not null)
            {
                await own.CommitAsync(ct);
            }
            return written;
        }

        // ---------------------------------------------------------------- planning

        public Task<int> ResolverDisableAsync(NotificationsDbContext db, Guid tenantId, string key, string managedBy, string definitionHash, DateTimeOffset now,
            CancellationToken ct)
            => ExecuteAsync(db, """
                UPDATE notifications.recipient_resolvers
                SET enabled = 0, definition_hash = @hash, updated_at = @now
                WHERE tenant_id = @tenant AND [key] = @key AND kind = @key AND managed_by = @managed_by AND enabled = 1;
                """, [Id("tenant", tenantId), Text("key", key), Text("managed_by", managedBy), Text("hash", definitionHash), Time("now", now)], ct);

        public Task<int> ResolverEnsureAsync(NotificationsDbContext db, Guid tenantId, Guid id, string key, string[] handles, string settings, bool enabled,
            string managedBy, string definitionHash, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, """
                MERGE notifications.recipient_resolvers WITH (HOLDLOCK) AS c
                USING (SELECT @tenant AS tenant_id, @key AS [key]) AS s ON c.tenant_id = s.tenant_id AND c.[key] = s.[key]
                WHEN MATCHED AND c.kind = @key
                    AND (c.enabled IS DISTINCT FROM @enabled OR c.handles IS DISTINCT FROM @handles OR c.managed_by IS DISTINCT FROM @managed_by
                         OR c.definition_hash IS DISTINCT FROM @hash) THEN
                    UPDATE SET enabled = @enabled, handles = @handles, managed_by = @managed_by, definition_hash = @hash, updated_at = @now
                WHEN NOT MATCHED THEN
                    INSERT (tenant_id, id, [key], kind, handles, settings, secret_ref, enabled, managed_by, definition_hash, updated_at)
                    VALUES (@tenant, @id, @key, @key, @handles, @settings, NULL, @enabled, @managed_by, @hash, @now);
                """, [Id("tenant", tenantId), Id("id", id), Text("key", key), Strings("handles", handles), Max("settings", settings), Bit("enabled", enabled),
                    Text("managed_by", managedBy), Text("hash", definitionHash), Time("now", now)], ct);

        public Task<int> SubscribersUpsertAsync(NotificationsDbContext db, Guid tenantId, DateTimeOffset now, Guid[] ids, string[] sources, string[] externalIds,
            string?[] names, string?[] locales, string?[] timeZones, CancellationToken ct)
        {
            var rows = JsonSerializer.Serialize(ids.Select((_, i) => new
            {
                id = SqlServerIds.Hex(ids[i]), source = sources[i], external_id = externalIds[i], name = names[i], locale = locales[i], time_zone = timeZones[i],
            }));
            return ExecuteAsync(db, $"""
                MERGE notifications.subscribers WITH (HOLDLOCK) AS s
                USING (
                    SELECT CONVERT(binary(16), u.id, 2) AS id, u.[source], u.external_id, u.name, u.locale, u.time_zone
                    FROM OPENJSON(@rows) WITH (id varchar(32) '$.id', [source] nvarchar(63) {Cs} '$.source', external_id nvarchar(200) {Cs} '$.external_id',
                        name nvarchar(200) {Cs} '$.name', locale nvarchar(35) {Cs} '$.locale', time_zone nvarchar(64) {Cs} '$.time_zone') AS u) AS u
                ON s.tenant_id = @tenant AND s.[source] = u.[source] AND s.external_id = u.external_id
                WHEN MATCHED AND ((u.name IS NOT NULL AND u.name IS DISTINCT FROM s.name)
                                  OR (u.locale IS NOT NULL AND u.locale IS DISTINCT FROM s.locale)
                                  OR (u.time_zone IS NOT NULL AND u.time_zone IS DISTINCT FROM s.time_zone)) THEN
                    UPDATE SET name = COALESCE(u.name, s.name), locale = COALESCE(u.locale, s.locale), time_zone = COALESCE(u.time_zone, s.time_zone)
                WHEN NOT MATCHED THEN
                    INSERT (tenant_id, id, [source], external_id, name, locale, time_zone, created_at, version)
                    VALUES (@tenant, u.id, u.[source], u.external_id, u.name, u.locale, u.time_zone, @now, 0);
                """, [Id("tenant", tenantId), Time("now", now), Max("rows", rows)], ct);
        }

        public Task<int> ContactPointsStoreAsync(NotificationsDbContext db, Guid tenantId, string keyId, DateTimeOffset now, string health, Guid[] ids,
            Guid[] subscriberIds, string[] channels, string[] addresses, string[] addressHashes, bool[] verified, string[] sources, string[] masks,
            int maxPerPerson, CancellationToken ct)
        {
            var rows = JsonSerializer.Serialize(ids.Select((_, i) => new
            {
                id = SqlServerIds.Hex(ids[i]), subscriber_id = SqlServerIds.Hex(subscriberIds[i]), channel = channels[i], address = addresses[i],
                address_hash = addressHashes[i], verified = verified[i], source = sources[i], masked = masks[i],
            }));
            return ExecuteAsync(db, $"""
                WITH k AS (
                    SELECT CONVERT(binary(16), u.id, 2) AS id, CONVERT(binary(16), u.subscriber_id, 2) AS subscriber_id, u.channel, u.address, u.address_hash,
                        u.verified, u.[source], u.masked,
                        CASE WHEN EXISTS (SELECT 1 FROM notifications.contact_points e WHERE e.tenant_id = @tenant AND e.subscriber_id = CONVERT(binary(16), u.subscriber_id, 2)
                            AND e.channel = u.channel AND e.address_hash = u.address_hash) THEN 1 ELSE 0 END AS known
                    FROM OPENJSON(@rows) WITH (id varchar(32) '$.id', subscriber_id varchar(32) '$.subscriber_id', channel nvarchar(20) {Cs} '$.channel',
                        address nvarchar(4000) {Cs} '$.address', address_hash nvarchar(64) {Cs} '$.address_hash', verified bit '$.verified',
                        [source] nvarchar(63) {Cs} '$.source', masked nvarchar(400) {Cs} '$.masked') AS u),
                -- Each new address ranked among the person's new ones only: those they have already count once, in the COUNT below.
                ranked AS (SELECT k.*, ROW_NUMBER() OVER (PARTITION BY k.subscriber_id, k.known ORDER BY k.channel, k.address_hash) AS n FROM k)
                MERGE notifications.contact_points WITH (HOLDLOCK) AS c
                USING (
                    -- One the person has already is updated; a new one only while the person stays within the limit in all, counting the new ones
                    -- before it in this statement, so a source can't grow a person's list plan after plan.
                    SELECT * FROM ranked u
                    WHERE u.known = 1
                       OR (SELECT COUNT(*) FROM notifications.contact_points e WHERE e.tenant_id = @tenant AND e.subscriber_id = u.subscriber_id) + u.n <= @max) AS u
                ON c.tenant_id = @tenant AND c.subscriber_id = u.subscriber_id AND c.channel = u.channel AND c.address_hash = u.address_hash
                WHEN MATCHED AND c.verified_at IS NULL AND u.verified = 1 THEN
                    UPDATE SET verified_at = @now, verified_by = u.[source]
                WHEN NOT MATCHED THEN
                    INSERT (tenant_id, id, subscriber_id, channel, address, address_hash, key_id, masked, verified_at, verified_by, health, created_at)
                    VALUES (@tenant, u.id, u.subscriber_id, u.channel, u.address, u.address_hash, @key_id, u.masked,
                        CASE WHEN u.verified = 1 THEN @now END, CASE WHEN u.verified = 1 THEN u.[source] END, @health, @now);
                """, [Id("tenant", tenantId), Text("key_id", keyId), Time("now", now), Text("health", health), Max("rows", rows), Int("max", maxPerPerson)], ct);
        }

        // ---------------------------------------------------------------- storms

        public async Task<int> StormMinuteCountAsync(NotificationsDbContext db, Guid tenantId, string route, DateTimeOffset minute, int n, CancellationToken ct)
            => (await QueryAsync(db, """
                MERGE notifications.route_minutes WITH (HOLDLOCK) AS m
                USING (SELECT @tenant AS tenant_id, @route AS route_key, @minute AS [minute]) AS s
                ON m.tenant_id = s.tenant_id AND m.route_key = s.route_key AND m.[minute] = s.[minute]
                WHEN MATCHED THEN UPDATE SET [count] = m.[count] + @n
                WHEN NOT MATCHED THEN INSERT (tenant_id, route_key, [minute], [count]) VALUES (@tenant, @route, @minute, @n)
                OUTPUT inserted.[count];
                """, [Id("tenant", tenantId), Text("route", route), Time("minute", minute), Int("n", n)], r => r.GetInt32(0), ct)).Single();

        public Task<int> StormStartAsync(NotificationsDbContext db, Guid tenantId, Guid id, string route, DateTimeOffset now, int peak, int digested, CancellationToken ct)
            => ExecuteAsync(db, """
                INSERT INTO notifications.storms (tenant_id, id, route_key, started_at, last_high_at, peak, digested)
                SELECT @tenant, @id, @route, @now, @now, @peak, @digested
                WHERE NOT EXISTS (SELECT 1 FROM notifications.storms WITH (UPDLOCK, HOLDLOCK) WHERE tenant_id = @tenant AND route_key = @route AND ended_at IS NULL);
                """, [Id("tenant", tenantId), Id("id", id), Text("route", route), Time("now", now), Int("peak", peak), Int("digested", digested)], ct);

        // ---------------------------------------------------------------- workflows

        public Task<int> WorkflowThrottleEntryInsertAsync(NotificationsDbContext db, Guid tenantId, Guid notificationId, int step, string typeKey, string key,
            DateTimeOffset windowStart, CancellationToken ct)
            => ExecuteAsync(db, """
                INSERT INTO notifications.throttle_entries (tenant_id, notification_id, step, type_key, [key], window_start)
                VALUES (@tenant, @notification, @step, @type, @key, @window_start);
                """, [Id("tenant", tenantId), Id("notification", notificationId), Int("step", step), Text("type", typeKey), Text("key", key), Time("window_start", windowStart)], ct);

        public Task<int> WorkflowDigestInsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, string typeKey, string by, string key, string open,
            DateTimeOffset now, DateTimeOffset closes, bool dryRun, CancellationToken ct)
            => ExecuteAsync(db, """
                INSERT INTO notifications.digests (tenant_id, id, type_key, [by], [key], state, opens_at, closes_at, members, version, next_at, step_failures, dry_run)
                VALUES (@tenant, @id, @type, @by, @key, @open, @now, @closes, 0, 0, @closes, 0, @dry_run);
                """, [Id("tenant", tenantId), Id("id", id), Text("type", typeKey), Text("by", by), Text("key", key), Text("open", open), Time("now", now),
                    Time("closes", closes), Bit("dry_run", dryRun)], ct);

        private const string DigestClosing = """
            UPDATE notifications.digests SET state = @closed, closed_at = @now
            WHERE tenant_id = @tenant AND id = @id AND state = @open AND version = @version;
            """;

        public Task<int> DigestCloseAsync(NotificationsDbContext db, Guid tenantId, Guid id, int version, string closed, string open, DateTimeOffset now, CancellationToken ct)
            => ExecuteAsync(db, DigestClosing, [Id("tenant", tenantId), Id("id", id), Int("version", version), Text("closed", closed), Text("open", open), Time("now", now)], ct);

        public int DigestClose(NotificationsDbContext db, Guid tenantId, Guid id, int version, string closed, string open, DateTimeOffset now)
            => Execute(db, DigestClosing, [Id("tenant", tenantId), Id("id", id), Int("version", version), Text("closed", closed), Text("open", open), Time("now", now)]);
    }
}
