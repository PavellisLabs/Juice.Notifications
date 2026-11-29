using Juice.Notifications.Data.Dialect;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.PostgreSQL
{
    /// <summary>
    /// PostgreSQL advisory locks, as the pipeline has always taken them: the transaction-scoped ones for provisioning (<c>hashtext</c> of one
    /// name) and for the catalog, throttles and digests (a space, then <c>hashtext</c> of the key), and a session lock per inbox item.
    /// </summary>
    public sealed class PostgresLocks : IDbLocks
    {
        /// <summary>The catalog's first key, apart from any other lock the service may take.</summary>
        internal const int CatalogSpace = 0x1B0C;

        /// <summary>Advisory locks of throttles.</summary>
        internal const int ThrottleSpace = 0x1B0D;

        /// <summary>Advisory locks of digests.</summary>
        internal const int DigestSpace = 0x1B0E;

        internal const string ProvisioningKey = "juice-notifications:provisioning";

        public Task LockAsync(DbContext db, LockSpace space, string key, bool shared, CancellationToken ct)
        {
            if (space == LockSpace.Provisioning && key == ProvisioningKey && !shared)
            {
                return db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('juice-notifications:provisioning'))", ct);
            }
            if (space == LockSpace.Provisioning)
            {
                return shared
                    ? db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared(hashtext({key}))", ct)
                    : db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({key}))", ct);
            }
            var first = First(space);
            return shared
                ? db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared({first}, hashtext({key}))", ct)
                : db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({first}, hashtext({key}))", ct);
        }

        public void Lock(DbContext db, LockSpace space, string key)
        {
            if (space == LockSpace.Provisioning)
            {
                db.Database.ExecuteSql($"SELECT pg_advisory_xact_lock(hashtext({key}))");
                return;
            }
            var first = First(space);
            db.Database.ExecuteSql($"SELECT pg_advisory_xact_lock({first}, hashtext({key}))");
        }

        public Task<bool> TryLockSessionAsync(DbContext db, string name, CancellationToken ct)
            => db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended({name}, 0)) AS \"Value\"").SingleAsync(ct);

        public Task ReleaseSessionAsync(DbContext db, string name)
            => db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({name}, 0))", CancellationToken.None);

        public async Task ReleaseAllSessionAsync(DbContext db)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock_all()", CancellationToken.None);
            }
            catch
            {
            }
        }

        private static int First(LockSpace space) => space switch
        {
            LockSpace.Catalog => CatalogSpace,
            LockSpace.Throttle => ThrottleSpace,
            LockSpace.Digest => DigestSpace,
            _ => throw new ArgumentOutOfRangeException(nameof(space), space, "No such lock space."),
        };
    }
}
