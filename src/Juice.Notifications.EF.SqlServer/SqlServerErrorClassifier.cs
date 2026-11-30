using System.Reflection;
using System.Text.RegularExpressions;
using Juice.Notifications.Data.Dialect;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// SQL Server's errors, as the pipeline reads them (design D17): a unique key taken (2601, 2627), a foreign key (547), and a transaction the
    /// server ended (a deadlock 1205, a lock timeout 1222, a snapshot update conflict 3960). The constraint is the longest name of
    /// <see cref="Constraints"/> the message contains, so the answer doesn't depend on the server's language: SQL Server's messages name it
    /// inside a sentence, and there is no separate field.
    /// </summary>
    public sealed partial class SqlServerErrorClassifier :IDbErrorClassifier
    {
        private static readonly string[] ConstraintNames = typeof(Constraints).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!)
            .OrderByDescending(n => n.Length).ToArray();

        /// <summary>Errors that say the connection (not the work) failed: a network error, a server going away, an Azure SQL failover.</summary>
        private static readonly HashSet<int> ConnectionNumbers =
        [
            -1, 2, 20, 40, 53, 64, 121, 233, 258, 1231, 4060, 10053, 10054, 10060, 10061, 10928, 10929, 11001, 40143, 40197, 40501, 40613, 49918, 49919, 49920,
        ];

        public DbConflict? Classify(Exception ex)
        {
            for (var e = ex; e is not null; e = e.InnerException)
            {
                switch (e)
                {
                    case DbUpdateConcurrencyException:
                        return new DbConflict(ConflictKind.RowGone, null);
                    case SqlServerLockDeadlockException:
                        return new DbConflict(ConflictKind.Aborted, null);
                    case SqlException sql:
                        foreach (SqlError error in sql.Errors)
                        {
                            switch (error.Number)
                            {
                                case 2601 or 2627:
                                    return new DbConflict(ConflictKind.Unique, Longest(error.Message));
                                case 547:
                                    // A check is not a reference: it is the work's own error, as on PostgreSQL.
                                    return error.Message.Contains(SqlServerModel.HoldCheck, StringComparison.Ordinal)
                                        ? null : new DbConflict(ConflictKind.ForeignKey, Longest(error.Message));
                                case 1205 or 1222 or 3960:
                                    return new DbConflict(ConflictKind.Aborted, null);
                            }
                        }
                        return null;
                }
            }
            return null;
        }

        public bool IsConnectionFailure(Exception ex)
        {
            for (var e = ex; e is not null; e = e.InnerException)
            {
                // No connection free in the pool: SqlClient's own InvalidOperationException, as Npgsql's "pool has been exhausted".
                if (e is InvalidOperationException && e.Message.Contains(PoolExhausted, StringComparison.Ordinal))
                {
                    return true;
                }
                if (e is SqlException sql)
                {
                    // The server answered with an error about the work (a deadlock, a constraint) is not a connection failure; nor is a command's
                    // timeout (-2 on a running statement). A timeout while opening (-2 too) is.
                    return sql.Errors.Cast<SqlError>().Any(error => ConnectionNumbers.Contains(error.Number)) || IsConnectTimeout(sql);
                }
            }
            return false;
        }

        private const string PoolExhausted = "prior to obtaining a connection from the pool";

        /// <summary>
        /// A timeout (-2) raised while opening a connection, as against one on a running statement: by SqlClient's message ("Connection Timeout
        /// Expired", not "Execution Timeout Expired") or, as the message is localized, by the open in the stack the exception was raised through.
        /// </summary>
        private static bool IsConnectTimeout(SqlException sql)
            => sql.Errors.Cast<SqlError>().Any(error => error.Number == -2)
                && (sql.Errors.Cast<SqlError>().Any(error => error.Message.StartsWith("Connection Timeout Expired", StringComparison.OrdinalIgnoreCase))
                    || IsOpenStack(sql.StackTrace));

        /// <summary>
        /// Whether a stack is that of an open: a frame of <c>SqlConnection.Open</c>/<c>OpenAsync</c>/<c>TryOpen</c>, of the connection being
        /// made (<c>TdsParser.Connect</c>, <c>SqlConnectionFactory.CreateConnection</c>, the internal connection's constructor) or of the pool
        /// creating or waiting for one. Not <c>SqlInternalConnection</c> alone: its <c>OnError</c> is in the stack of every -2, a running
        /// statement's included.
        /// </summary>
        internal static bool IsOpenStack(string? stack)
            => stack is not null && OpenFrame().IsMatch(stack);

        [GeneratedRegex(@"SqlConnection\.(Try)?Open|TdsParser\.Connect|SqlConnectionFactory\.CreateConnection|SqlInternalConnectionTds\.\.ctor|ConnectionPool\w*\.(CreateObject|UserCreateRequest|TryGetConnection|WaitForPendingOpen)")]
        private static partial Regex OpenFrame();

        /// <summary>The longest constraint name of the model the message contains, or null (the kind alone is the answer).</summary>
        internal static string? Longest(string message)
            => ConstraintNames.FirstOrDefault(name => message.Contains(name, StringComparison.Ordinal));
    }

    /// <summary>A lock request ended as a deadlock victim (<c>sp_getapplock</c> returns -3): a conflict the caller's retry handles, as any deadlock.</summary>
    public sealed class SqlServerLockDeadlockException(string message) : Exception(message);
}
