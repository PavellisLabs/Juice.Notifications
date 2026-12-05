using Juice.Messaging.Diagnostics;
using Juice.Notifications.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Juice.Notifications
{
    /// <summary>
    /// The fetch of each polling loop runs in <see cref="Polling.PollAsync"/> (Juice 10.17): an idle poll leaves no trace (its database spans are
    /// dropped instead of becoming one root trace per poll) and counts in <c>juice.messaging.poll.cycles{juice.worker,result}</c>. Only the
    /// fetch is wrapped: work on what it found (a stage step, a send) runs outside, so it continues its producer's trace.
    /// </summary>
    public static class Polls
    {
        /// <summary>The worker names (a metric attribute: a fixed set, never a machine name or an id).</summary>
        public const string ProducerEvents = "notifications.producer-events";
        public const string FailureEvents = "notifications.failure-events";
        public const string Retention = "notifications.retention";
        public const string Backlog = "notifications.backlog";
        public const string DeviceSweep = "notifications.device-sweep";

        /// <summary>A stage's claims: stage names are a fixed set.</summary>
        public static string Stage(string stageName) => "notifications.stage." + stageName;

        /// <summary>
        /// Begins a transaction and takes the rows the query locks, as one poll. An empty batch is rolled back inside it, so an idle poll
        /// leaves no database call outside. The caller owns the transaction (a failed poll disposes it here).
        /// </summary>
        internal static async Task<(IDbContextTransaction Transaction, List<T> Rows)> LockBatchAsync<T>(string worker, NotificationsDbContext db,
            Func<CancellationToken, Task<List<T>>> query, CancellationToken ct)
            => await Polling.PollAsync(worker, async token =>
            {
                var transaction = await db.Database.BeginTransactionAsync(token);
                try
                {
                    var rows = await query(token);
                    if (rows.Count == 0)
                    {
                        await transaction.RollbackAsync(token);
                    }
                    return (Transaction: transaction, Rows: rows);
                }
                catch
                {
                    await transaction.DisposeAsync();
                    throw;
                }
            }, taken => taken.Rows.Count > 0, ct);
    }
}
