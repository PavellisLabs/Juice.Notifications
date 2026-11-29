using System.Text.RegularExpressions;
using Juice.Notifications.Data.Dialect;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.SqlServer
{
    public sealed partial class SqlServerSql
    {
        // ---------------------------------------------------------------- failure events

        public async Task<List<MarkedRow>> FailureEventMarkedDeliveriesAsync(NotificationsDbContext db, Guid after, int batch, CancellationToken ct)
            => await QueryAsync(db, """
                -- In id order, as the filtered index ix_deliveries_failure_check gives them.
                SELECT TOP (@batch) tenant_id, id FROM notifications.deliveries WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE failure_check_due = 1 AND id > @after
                ORDER BY id;
                """, [Id("after", after), Int("batch", batch)], r => new MarkedRow(ReadId(r, 0), ReadId(r, 1)), ct);

        public async Task<List<LockedRecipient>> FailureEventLockRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid[] recipientIds, CancellationToken ct)
            => await QueryAsync(db, $"""
                SELECT tenant_id, id, failure_raised_at, outcome, next_at FROM notifications.notification_recipients WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE tenant_id = @tenant AND id IN ({IdSet("@recipients")}) ORDER BY id;
                """, [Id("tenant", tenantId), Ids("recipients", recipientIds)], ReadRecipient, ct);

        public async Task<List<LockedRecipient>> FailureEventDueRecipientsAsync(NotificationsDbContext db, string settledPredicate, int batch, CancellationToken ct)
            => await QueryAsync(db, $"""
                SELECT TOP (@batch) tenant_id, id, failure_raised_at, outcome, next_at FROM notifications.notification_recipients WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE failure_check_due = 1 AND {TSql(settledPredicate)}
                ORDER BY id;
                """, [Int("batch", batch)], ReadRecipient, ct);

        private static LockedRecipient ReadRecipient(Microsoft.Data.SqlClient.SqlDataReader r)
            => new(ReadId(r, 0), ReadId(r, 1), ReadTime(r, 2), r.GetString(3), ReadTime(r, 4));

        /// <summary>A predicate over literals as the model's partial index writes it in T-SQL (<c>NOT IN</c> as <c>&lt;&gt;</c>), so the index serves it.</summary>
        private static string TSql(string predicate)
            => Regex.Replace(predicate, @"(\w+) NOT IN \(([^)]*)\)", m => string.Join(" AND ", m.Groups[2].Value.Split(',').Select(v => $"{m.Groups[1].Value} <> {v.Trim()}")),
                RegexOptions.CultureInvariant);

        // ---------------------------------------------------------------- producer events

        public Task<List<ProducerEvent>> ProducerEventsLockBatchAsync(NotificationsDbContext db, int batch, CancellationToken ct)
            => db.ProducerEvents.FromSqlRaw(
                    "SELECT TOP ({0}) * FROM notifications.producer_events WITH (UPDLOCK, READPAST, ROWLOCK) ORDER BY created_at, id", batch)
                .AsNoTracking().OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(ct);

        // ---------------------------------------------------------------- retry and retention

        public async Task<List<Guid>> RetryLockDeliveriesAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct)
            => await QueryAsync(db, $"""
                SELECT id FROM notifications.deliveries WITH (UPDLOCK, ROWLOCK)
                WHERE tenant_id = @tenant AND id IN ({IdSet("@deliveries")}) ORDER BY id;
                """, [Id("tenant", tenantId), Ids("deliveries", deliveryIds)], r => ReadId(r, 0), ct);

        public async Task RetryLockRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct)
            => await QueryAsync(db, $"""
                SELECT r.id FROM notifications.notification_recipients r WITH (UPDLOCK, ROWLOCK)
                WHERE r.tenant_id = @tenant
                  AND r.id IN (SELECT i.recipient_id FROM notifications.delivery_items i WHERE i.tenant_id = @tenant AND i.delivery_id IN ({IdSet("@deliveries")}))
                ORDER BY r.id;
                """, [Id("tenant", tenantId), Ids("deliveries", deliveryIds)], r => 0, ct);

        public async Task RetryLockRequestsAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct)
            => await QueryAsync(db, $"""
                SELECT q.id FROM notifications.requests q WITH (REPEATABLEREAD, ROWLOCK)
                WHERE q.tenant_id = @tenant
                  AND q.id IN (SELECT i.request_id FROM notifications.delivery_items i WHERE i.tenant_id = @tenant AND i.delivery_id IN ({IdSet("@deliveries")}))
                ORDER BY q.id;
                """, [Id("tenant", tenantId), Ids("deliveries", deliveryIds)], r => 0, ct);

        public async Task RetentionLockRequestAsync(NotificationsDbContext db, Guid tenantId, Guid requestId, CancellationToken ct)
            => await QueryAsync(db, """
                -- FOR UPDATE is exclusive: it waits for a shared lock (a retry's, RetryLockRequestsAsync), which UPDLOCK would not.
                SELECT id FROM notifications.requests WITH (XLOCK, ROWLOCK) WHERE tenant_id = @tenant AND id = @id;
                """, [Id("tenant", tenantId), Id("id", requestId)], r => 0, ct);
    }
}
