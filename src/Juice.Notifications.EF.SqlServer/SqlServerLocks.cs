using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Juice.Notifications.Data.Dialect;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// The pipeline's locks on SQL Server: <c>sp_getapplock</c>, the application lock manager. A lock is named by <see cref="Resource"/>, a name
    /// of at most 255 characters whatever the key (the procedure takes no more), and is held by the transaction (xact locks: released at commit or
    /// rollback) or by the session (the inbox's item lock). Nothing here returns without the lock: any answer but "granted" throws.
    /// </summary>
    public sealed class SqlServerLocks : IDbLocks
    {
        private const string Procedure = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = @mode, @LockOwner = @owner, @LockTimeout = @timeout;
            SELECT @result AS Value;
            """;

        // The names a connection holds as session locks, kept so a connection going back to the pool can be cleaned: there is no "release all".
        private static readonly ConditionalWeakTable<DbConnection, Dictionary<string, int>> Held = [];

        /// <summary>
        /// <c>jn:{space}:{hex(SHA-256(UTF-8 key))}</c>: under 255 characters for any key, including an empty one. The key is taken as the server
        /// compares one (<c>RTRIM</c>: trailing spaces, and only spaces, don't count), so the lock of <c>k </c> is the lock of <c>k</c> and a
        /// count of rows by the key (<c>e.Key == key</c>) is always guarded by the lock a writer of an equal key holds.
        /// </summary>
        public static string Resource(string space, string key)
            => $"jn:{space.ToLowerInvariant()}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key.TrimEnd(' '))))}";

        public async Task LockAsync(DbContext db, LockSpace space, string key, bool shared, CancellationToken ct)
        {
            RequireTransaction(db);
            var resource = Resource(space.ToString(), key);
            var result = await RunAsync(db, Args(resource, shared ? "Shared" : "Exclusive", "Transaction", -1), ct);
            Check(result, resource);
        }

        /// <summary>The procedure, with a cancel of the caller's token that reaches it (a lock being waited for) as a cancellation, not SqlClient's SqlException.</summary>
        private static async Task<int> RunAsync(DbContext db, object[] args, CancellationToken ct)
        {
            try
            {
                return (await db.Database.SqlQueryRaw<int>(Procedure, args).ToListAsync(ct)).Single();
            }
            catch (Exception ex) when (ct.IsCancellationRequested && (ex is SqlException || ex.InnerException is SqlException))
            {
                throw new OperationCanceledException(ex.Message, ex, ct);
            }
        }

        public void Lock(DbContext db, LockSpace space, string key)
        {
            RequireTransaction(db);
            var resource = Resource(space.ToString(), key);
            var result = db.Database.SqlQueryRaw<int>(Procedure, Args(resource, "Exclusive", "Transaction", -1)).ToList().Single();
            Check(result, resource);
        }

        public async Task<bool> TryLockSessionAsync(DbContext db, string name, CancellationToken ct)
        {
            var resource = Resource("session", name);
            // Counted before the call: whether the server granted it before a failure reached us is not known, and the caller then releases
            // everything this connection holds (ReleaseAllSessionAsync) before it goes back to the pool.
            Track(db, resource, +1);
            var result = await RunAsync(db, Args(resource, "Exclusive", "Session", 0), ct);
            if (result >= 0)
            {
                return true;
            }
            Track(db, resource, -1);
            if (result == -1)
            {
                return false; // held by another session: not waited for
            }
            Check(result, resource);
            return false;
        }

        public async Task ReleaseSessionAsync(DbContext db, string name)
        {
            var resource = Resource("session", name);
            await db.Database.ExecuteSqlRawAsync(Release, [new SqlParameter("resource", resource)], CancellationToken.None);
            Track(db, resource, -1);
        }

        public async Task ReleaseAllSessionAsync(DbContext db)
        {
            try
            {
                var connection = db.Database.GetDbConnection();
                string[] names;
                if (!Held.TryGetValue(connection, out var table))
                {
                    return;
                }
                lock (table)
                {
                    names = [.. table.Keys];
                    table.Clear();
                }
                foreach (var resource in names)
                {
                    await db.Database.ExecuteSqlRawAsync(ReleaseEvery, [new SqlParameter("resource", resource)], CancellationToken.None);
                }
            }
            catch
            {
                // Best effort: a broken connection holds no lock, and the pool resets the others.
            }
        }

        private const string Release = """
            BEGIN TRY
                EXEC sys.sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';
            END TRY
            BEGIN CATCH
            END CATCH
            """;

        private const string ReleaseEvery = """
            DECLARE @i int = 0, @result int = 0;
            BEGIN TRY
                WHILE @result = 0 AND @i < 32
                BEGIN
                    EXEC @result = sys.sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';
                    SET @i += 1;
                END
            END TRY
            BEGIN CATCH
            END CATCH
            """;

        private static object[] Args(string resource, string mode, string owner, int timeout)
            =>
            [
                new SqlParameter("resource", SqlDbType.NVarChar, 255) { Value = resource },
                new SqlParameter("mode", SqlDbType.VarChar, 32) { Value = mode },
                new SqlParameter("owner", SqlDbType.VarChar, 32) { Value = owner },
                new SqlParameter("timeout", SqlDbType.Int) { Value = timeout },
            ];

        private static int Track(DbContext db, string resource, int by)
        {
            var table = Held.GetOrCreateValue(db.Database.GetDbConnection());
            lock (table)
            {
                var count = table.GetValueOrDefault(resource) + by;
                if (count <= 0)
                {
                    table.Remove(resource);
                    return 0;
                }
                table[resource] = count;
                return count;
            }
        }

        private static void RequireTransaction(DbContext db)
        {
            if (db.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("A transaction lock lasts until its transaction ends: begin one first.");
            }
        }

        private static void Check(int result, string resource)
        {
            switch (result)
            {
                case >= 0:
                    return;
                case -3:
                    throw new SqlServerLockDeadlockException($"The lock request {resource} was chosen as a deadlock victim.");
                default:
                    throw new InvalidOperationException($"The lock {resource} wasn't granted (sp_getapplock returned {result}).");
            }
        }
    }
}
