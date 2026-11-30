using Juice.Notifications.Data;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Configuration
{
    /// <summary>The enabled integrations no installed provider sends through (M57), for a host's readiness.</summary>
    public static class IntegrationGaps
    {
        /// <summary>
        /// Reads the distinct (channel, kind) pairs of the enabled integrations, which are few, and only for the pairs with no provider counts and
        /// names the rows: nothing scans every tenant's integrations into memory.
        /// </summary>
        public static async Task<IntegrationGap> ReadAsync(NotificationsDbContext db, IEnumerable<INotificationProvider> installed, CancellationToken ct = default)
        {
            var pairs = await db.Integrations.AsNoTracking().Where(i => i.Enabled).Select(i => new { i.Channel, i.Kind }).Distinct().ToListAsync(ct);
            var count = 0;
            var keys = new List<string>();
            foreach (var pair in pairs.Where(p => ConfigurationQueries.NoProvider(installed, p.Channel, p.Kind)))
            {
                var rows = db.Integrations.AsNoTracking().Where(i => i.Enabled && i.Channel == pair.Channel && i.Kind == pair.Kind);
                count += await rows.CountAsync(ct);
                keys.AddRange(await rows.OrderBy(i => i.Key).Select(i => i.Key).Take(IntegrationGap.MaxKeys).ToListAsync(ct));
            }
            return new IntegrationGap { Count = count, Keys = [.. keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(IntegrationGap.MaxKeys)] };
        }
    }
}
