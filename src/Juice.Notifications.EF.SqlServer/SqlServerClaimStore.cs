using System.Collections.Concurrent;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// Claims with one statement (design §11): an updatable CTE picks the due rows <c>WITH (UPDLOCK, READPAST, ROWLOCK)</c>, in claim order, and
    /// the update gives them the worker's name, a lease and <c>version + 1</c>, <c>OUTPUT</c>ing <c>tenant_id, id, version</c>. READPAST keeps two
    /// workers off the same row; the version they get back fences every later write. <c>UPDATE TOP</c> takes no ORDER BY, so the TOP sits in the
    /// CTE (owner decision 5). Leases use the database's clock (<c>SYSUTCDATETIME()</c>) and are stored as UTC. Table and column names come from the
    /// EF model, so a rename can't leave this SQL behind.
    /// </summary>
    public sealed class SqlServerClaimStore(NotificationsDbContext db) : IClaimStore
    {
        private sealed record Sql(string Claim, string Renew, string Release);

        // Per model and entity: another model (a test context, another schema) may map the same entity elsewhere.
        private static readonly ConcurrentDictionary<(IModel, Type), Sql> Statements = new();

        public async Task<IReadOnlyList<Claim>> ClaimAsync<T>(string worker, int batch, TimeSpan lease, DateTimeOffset now, CancellationToken ct)
            where T : Claimable, ITenantOwned
            => await RunAsync(For<T>().Claim, command =>
            {
                command.Parameters.Add(new SqlParameter("worker", SqlDbType.NVarChar, 200) { Value = worker });
                command.Parameters.Add(Time("now", now));
                command.Parameters.Add(Milliseconds("lease", lease));
                command.Parameters.Add(new SqlParameter("batch", SqlDbType.Int) { Value = batch });
            }, reader => new Claim(SqlServerIds.Read(reader.GetFieldValue<byte[]>(0)), SqlServerIds.Read(reader.GetFieldValue<byte[]>(1)), reader.GetInt32(2)), ct);

        public async Task<bool> RenewAsync<T>(Claim claim, TimeSpan lease, CancellationToken ct) where T : Claimable, ITenantOwned
            => (await RunAsync(For<T>().Renew, command =>
            {
                Key(command, claim);
                command.Parameters.Add(Milliseconds("lease", lease));
            }, reader => reader.GetInt32(0), ct)).Count == 1;

        public async Task<Released?> ReleaseAsync<T>(Claim claim, DateTimeOffset? nextAt, FailureBackoff? failure, CancellationToken ct)
            where T : Claimable, ITenantOwned
            => (await RunAsync(For<T>().Release, command =>
            {
                Key(command, claim);
                command.Parameters.Add(new SqlParameter("next_at", SqlDbType.DateTimeOffset) { Scale = 7, Value = nextAt is { } at ? at.ToUniversalTime() : DBNull.Value });
                command.Parameters.Add(new SqlParameter("failed", SqlDbType.Bit) { Value = failure is not null });
                command.Parameters.Add(Time("now", failure?.Now ?? DateTimeOffset.UnixEpoch));
                command.Parameters.Add(Milliseconds("backoff", failure?.Base ?? TimeSpan.Zero));
                command.Parameters.Add(Milliseconds("backoff_max", failure?.Max ?? TimeSpan.Zero));
            }, reader => new Released(reader.GetInt32(0), reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2)), ct))
                .SingleOrDefault();

        private static SqlParameter Time(string name, DateTimeOffset value) => new(name, SqlDbType.DateTimeOffset) { Scale = 7, Value = value.ToUniversalTime() };

        /// <summary>
        /// A span as whole milliseconds in a bigint: <c>DATEADD</c> takes an int (24.8 days of milliseconds), so a statement adds the seconds and then
        /// the milliseconds that are left (<see cref="Add"/>), and a long span is not cut short.
        /// </summary>
        internal static SqlParameter Milliseconds(string name, TimeSpan value)
            => new(name, SqlDbType.BigInt) { Value = (long)Math.Clamp(value.TotalMilliseconds, 0, MaxMilliseconds) };

        /// <summary>The most a statement adds: <see cref="int.MaxValue"/> seconds (68 years), what <c>DATEADD(SECOND, …)</c> takes; a longer span (up to <c>TimeSpan.MaxValue</c>) is this.</summary>
        internal const long MaxMilliseconds = int.MaxValue * 1000L;

        /// <summary><c>DATEADD</c> of a bigint count of milliseconds: whole seconds first, then the rest.</summary>
        private static string Add(string milliseconds, string from)
            => $"DATEADD(MILLISECOND, CAST(({milliseconds}) % 1000 AS int), DATEADD(SECOND, CAST(({milliseconds}) / 1000 AS int), {from}))";

        private static void Key(SqlCommand command, Claim claim)
        {
            command.Parameters.Add(new SqlParameter("tenant", SqlDbType.Binary, 16) { Value = SqlServerIds.Param(claim.TenantId) });
            command.Parameters.Add(new SqlParameter("id", SqlDbType.Binary, 16) { Value = SqlServerIds.Param(claim.Id) });
            command.Parameters.Add(new SqlParameter("version", SqlDbType.Int) { Value = claim.Version });
        }

        private Sql For<T>() => Statements.GetOrAdd((db.Model, typeof(T)), key => Build(key.Item1.FindEntityType(typeof(T))
            ?? throw new InvalidOperationException($"{typeof(T).Name} is not in the model.")));

        private async Task<List<TResult>> RunAsync<TResult>(string sql, Action<SqlCommand> parameters, Func<SqlDataReader, TResult> read, CancellationToken ct)
        {
            var connection = (SqlConnection)db.Database.GetDbConnection();
            var opened = connection.State != ConnectionState.Open;
            if (opened)
            {
                await connection.OpenAsync(ct);
            }
            try
            {
                await using var command = new SqlCommand(sql, connection, db.Database.CurrentTransaction?.GetDbTransaction() as SqlTransaction);
                parameters(command);
                var results = new List<TResult>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    results.Add(read(reader));
                }
                return results;
            }
            catch (SqlException ex) when (ct.IsCancellationRequested)
            {
                // A cancel that reaches a running command comes back from SqlClient as an error ("Operation cancelled by user"): the caller's cancellation.
                throw new OperationCanceledException(ex.Message, ex, ct);
            }
            finally
            {
                if (opened)
                {
                    await connection.CloseAsync();
                }
            }
        }

        private static Sql Build(IEntityType entity)
        {
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            string Column(string property) => Quote(entity.FindProperty(property)!.GetColumnName(table)!);
            var name = $"{Quote(entity.GetSchema()!)}.{Quote(entity.GetTableName()!)}";
            var (tenant, id, version) = (Column(nameof(ITenantOwned.TenantId)), Column(nameof(ITenantOwned.Id)), Column(nameof(Claimable.Version)));
            var (claimedBy, leaseUntil, nextAt) = (Column(nameof(Claimable.ClaimedBy)), Column(nameof(Claimable.LeaseUntil)), Column(nameof(Claimable.NextAt)));
            var failures = Column(nameof(Claimable.StepFailures));
            var key = $"t.{tenant} = @tenant AND t.{id} = @id AND t.{version} = @version";
            // Rows with a priority (deliveries) are claimed most urgent first, then by when they fell due, in the order of their claim index
            // (priority descending, next_at), so a claim reads the index rather than sorting the backlog.
            var order = entity.FindProperty("Priority") is { } priority
                ? $"d.{Quote(priority.GetColumnName(table)!)} DESC, d.{nextAt}"
                : $"d.{nextAt}";
            // The lease ends at the database's now, as UTC (a datetimeoffset at +00:00), whatever the server's time zone.
            const string clock = "SYSUTCDATETIME()";
            string until(string milliseconds) => $"TODATETIMEOFFSET({Add(milliseconds, clock)}, 0)";
            return new Sql(
                // The CTE holds the locks and the order; READPAST skips what another claim holds. The update is on the CTE (one table: updatable).
                Claim: $"""
                    WITH due AS (
                        SELECT TOP (@batch) d.{tenant}, d.{id}, d.{claimedBy}, d.{leaseUntil}, d.{version}
                        FROM {name} AS d WITH (UPDLOCK, READPAST, ROWLOCK)
                        WHERE d.{nextAt} <= @now AND (d.{leaseUntil} IS NULL OR d.{leaseUntil} < {clock})
                        ORDER BY {order})
                    UPDATE due
                    SET {claimedBy} = @worker, {leaseUntil} = {until("@lease")}, {version} = {version} + 1
                    OUTPUT inserted.{tenant}, inserted.{id}, inserted.{version};
                    """,
                // The version is the fence: a row claimed again since doesn't match, and its new owner's lease stands.
                Renew: $"""
                    UPDATE t SET {leaseUntil} = {until("@lease")}
                    OUTPUT inserted.{version}
                    FROM {name} AS t
                    WHERE {key};
                    """,
                // A failure's backoff is computed here, from the count it raises, so the row is never handed back due now in between. 2^n is
                // computed in bigint on at most 20, then capped: no overflow however many steps failed.
                Release: $"""
                    UPDATE t
                    SET {claimedBy} = NULL, {leaseUntil} = NULL, {version} = t.{version} + 1,
                        {nextAt} = CASE WHEN @failed = 1
                            THEN {Add("LEAST(@backoff * POWER(CAST(2 AS bigint), LEAST(t." + failures + ", 20)), @backoff_max)", "@now")}
                            ELSE COALESCE(@next_at, t.{nextAt}) END,
                        {failures} = CASE WHEN @failed = 1 THEN t.{failures} + 1 ELSE t.{failures} END
                    OUTPUT inserted.{version}, inserted.{failures}, inserted.{nextAt}
                    FROM {name} AS t
                    WHERE {key};
                    """);
        }

        private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";
    }
}
