using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Juice.Notifications.Data.Dialect;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// The pipeline's statements in T-SQL (design D17, phase 4b), one method for each of <see cref="INotificationsSql"/>, each keeping the
    /// <c>tenant_id</c> predicate of the PostgreSQL statement it stands for. How the PostgreSQL features are met:
    /// <list type="bullet">
    /// <item><c>ON CONFLICT DO NOTHING</c>: an <c>INSERT … WHERE NOT EXISTS (… WITH (UPDLOCK, HOLDLOCK))</c>; the unique index backs it up.</item>
    /// <item><c>ON CONFLICT DO UPDATE</c>: <c>MERGE … WITH (HOLDLOCK)</c> (the lock covers the key range, so two writers of one key queue).</item>
    /// <item><c>FOR UPDATE [SKIP LOCKED]</c>: <c>UPDLOCK, ROWLOCK</c> [and <c>READPAST</c>]; <c>FOR SHARE</c>: <c>REPEATABLEREAD</c>.</item>
    /// <item><c>= ANY(array)</c>, <c>unnest</c>: <c>OPENJSON</c> over one JSON parameter, however many ids.</item>
    /// <item><c>RETURNING</c>: <c>OUTPUT</c>. Advisory locks: <see cref="SqlServerLocks"/>.</item>
    /// </list>
    /// Ids go in as <see cref="SqlServerIds.Param"/> (a <c>byte[]</c>) or, in a JSON array, as <see cref="SqlServerIds.Hex"/>. Times go in as UTC.
    /// Strings that OPENJSON or an array produce are given the columns' collation, or comparing them with a column is a collation conflict.
    /// </summary>
    public sealed partial class SqlServerSql : IProviderBoundSql
    {
        public string EfProviderName => "Microsoft.EntityFrameworkCore.SqlServer";

        private const string Cs = "COLLATE " + SqlServerModel.Collation;

        public IDbLocks Locks { get; } = new SqlServerLocks();

        /// <summary>For tests: sees every command before it runs.</summary>
        internal static Action<SqlCommand>? Observer { get; set; }

        // ---------------------------------------------------------------- running

        private static async Task<int> ExecuteAsync(DbContext db, string sql, SqlParameter[] parameters, CancellationToken ct)
        {
            var connection = (SqlConnection)db.Database.GetDbConnection();
            await using var command = Command(db, connection, sql, parameters);
            var opened = connection.State != ConnectionState.Open;
            if (opened)
            {
                await connection.OpenAsync(ct);
            }
            try
            {
                return await command.ExecuteNonQueryAsync(ct);
            }
            catch (SqlException ex) when (ct.IsCancellationRequested)
            {
                // SqlClient reports a cancel that reaches a running command as an error ("Operation cancelled by user"): it is the caller's cancellation.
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

        private static int Execute(DbContext db, string sql, SqlParameter[] parameters)
        {
            var connection = (SqlConnection)db.Database.GetDbConnection();
            using var command = Command(db, connection, sql, parameters);
            var opened = connection.State != ConnectionState.Open;
            if (opened)
            {
                connection.Open();
            }
            try
            {
                return command.ExecuteNonQuery();
            }
            finally
            {
                if (opened)
                {
                    connection.Close();
                }
            }
        }

        private static async Task<List<T>> QueryAsync<T>(DbContext db, string sql, SqlParameter[] parameters, Func<SqlDataReader, T> read, CancellationToken ct)
        {
            var connection = (SqlConnection)db.Database.GetDbConnection();
            await using var command = Command(db, connection, sql, parameters);
            var opened = connection.State != ConnectionState.Open;
            if (opened)
            {
                await connection.OpenAsync(ct);
            }
            try
            {
                var rows = new List<T>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(read(reader));
                }
                return rows;
            }
            catch (SqlException ex) when (ct.IsCancellationRequested)
            {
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

        private static SqlCommand Command(DbContext db, SqlConnection connection, string sql, SqlParameter[] parameters)
        {
            foreach (var parameter in parameters)
            {
                // An id is a binary(16) (SqlServerIds): a uniqueidentifier parameter would match no row of a binary column, silently.
                if (parameter.SqlDbType == SqlDbType.UniqueIdentifier || parameter.DbType == DbType.Guid || parameter.Value is Guid)
                {
                    throw new InvalidOperationException($"Parameter @{parameter.ParameterName} is a Guid: ids go in as SqlServerIds.Param (binary(16)).");
                }
            }
            var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction() as SqlTransaction;
            if (db.Database.GetCommandTimeout() is { } timeout)
            {
                command.CommandTimeout = timeout;
            }
            command.Parameters.AddRange(parameters);
            Observer?.Invoke(command);
            return command;
        }

        // ---------------------------------------------------------------- parameters

        private static SqlParameter Id(string name, Guid value) => new(name, SqlDbType.Binary, 16) { Value = SqlServerIds.Param(value) };

        private static SqlParameter Id(string name, Guid? value) => new(name, SqlDbType.Binary, 16) { Value = (object?)SqlServerIds.ParamOrNull(value) ?? DBNull.Value };

        private static SqlParameter Text(string name, string? value)
            => new(name, SqlDbType.NVarChar, value is { Length: > 4000 } ? -1 : 4000) { Value = (object?)value ?? DBNull.Value };

        /// <summary>A text of any length, for JSON.</summary>
        private static SqlParameter Max(string name, string? value) => new(name, SqlDbType.NVarChar, -1) { Value = (object?)value ?? DBNull.Value };

        private static SqlParameter Time(string name, DateTimeOffset value) => new(name, SqlDbType.DateTimeOffset) { Scale = 7, Value = value.ToUniversalTime() };

        private static SqlParameter Time(string name, DateTimeOffset? value)
            => new(name, SqlDbType.DateTimeOffset) { Scale = 7, Value = value is { } at ? at.ToUniversalTime() : DBNull.Value };

        private static SqlParameter Int(string name, int value) => new(name, SqlDbType.Int) { Value = value };

        private static SqlParameter Bit(string name, bool value) => new(name, SqlDbType.Bit) { Value = value };

        /// <summary>Ids as a JSON array of 32 hex digits: <c>SELECT CONVERT(binary(16), j.value, 2) FROM OPENJSON(@name) AS j</c>.</summary>
        private static SqlParameter Ids(string name, IEnumerable<Guid> ids) => Max(name, JsonSerializer.Serialize(ids.Select(SqlServerIds.Hex)));

        /// <summary>Strings as a JSON array: <c>SELECT j.value COLLATE … FROM OPENJSON(@name) AS j</c> (or the column-typed JSON a model keeps).</summary>
        private static SqlParameter Strings(string name, IEnumerable<string> values) => Max(name, JsonSerializer.Serialize(values));

        /// <summary>The ids in a JSON parameter, as <c>binary(16)</c> values.</summary>
        private static string IdSet(string name) => $"SELECT CONVERT(binary(16), j.value, 2) FROM OPENJSON({name}) AS j";

        /// <summary>The strings in a JSON parameter, comparable with the model's columns.</summary>
        private static string StringSet(string name) => $"SELECT j.value {Cs} FROM OPENJSON({name}) AS j";

        private static Guid ReadId(SqlDataReader reader, int ordinal) => SqlServerIds.Read(reader.GetFieldValue<byte[]>(ordinal));

        private static DateTimeOffset? ReadTime(SqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        /// <summary>The write of a row once: an insert that finds the row (by <paramref name="existing"/>) already there writes nothing.</summary>
        private static string InsertUnless(string table, string columns, string values, string existing)
            => $"""
                INSERT INTO notifications.{table} ({columns})
                SELECT {values}
                WHERE NOT EXISTS (SELECT 1 FROM notifications.{table} WITH (UPDLOCK, HOLDLOCK) WHERE {existing});
                """;
    }
}
