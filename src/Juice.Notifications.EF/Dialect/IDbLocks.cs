using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.Dialect
{
    /// <summary>The namespaces of the pipeline's locks. PostgreSQL keeps its first keys (the catalog's 0x1B0C, the throttle's 0x1B0D, the digest's 0x1B0E).</summary>
    public enum LockSpace { Provisioning, Catalog, Throttle, Digest }

    /// <summary>Locks held in the database.</summary>
    public interface IDbLocks
    {
        /// <summary>Until the transaction ends. Never returns without the lock: a failure throws (a deadlock as a <see cref="ConflictKind.Aborted"/> conflict).</summary>
        Task LockAsync(DbContext db, LockSpace space, string key, bool shared, CancellationToken ct);

        /// <summary>The synchronous form of an exclusive <see cref="LockAsync"/> (the digest stage's give-up).</summary>
        void Lock(DbContext db, LockSpace space, string key);

        /// <summary>A session lock on the context's open connection, without waiting (the inbox's item lock, M56): whether it was granted.</summary>
        Task<bool> TryLockSessionAsync(DbContext db, string name, CancellationToken ct);

        Task ReleaseSessionAsync(DbContext db, string name);

        /// <summary>Best effort, before the connection goes back to the pool: the session holds no lock afterwards.</summary>
        Task ReleaseAllSessionAsync(DbContext db);
    }
}
