using System.Reflection;
using Juice.Notifications.Data;
using Juice.Notifications.Data.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Tests.SqlServer
{
    /// <summary>SQL Server's errors, as the pipeline reads them (design D17). A <see cref="SqlException"/> has no public constructor: it is built as the driver does.</summary>
    public sealed class SqlServerErrorTests
    {
        internal static SqlException Sql(int number, string message, Exception? inner = null)
        {
            var errorType = typeof(SqlError);
            var errorCtor = errorType.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).OrderByDescending(c => c.GetParameters().Length).First();
            var args = errorCtor.GetParameters().Select(p => p.Name switch
            {
                "infoNumber" => (object)number,
                "errorState" => (byte)1,
                "errorClass" => (byte)16,
                "server" => "server",
                "errorMessage" => message,
                "procedure" => "procedure",
                "lineNumber" => Convert.ChangeType(1, p.ParameterType),
                "win32ErrorCode" => Convert.ChangeType(0, p.ParameterType),
                _ => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null,
            }).ToArray();
            var error = errorCtor.Invoke(args);
            var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
            typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(collection, [error]);
            var create = typeof(SqlException).GetMethods(BindingFlags.NonPublic | BindingFlags.Static).First(m => m.Name == "CreateException" && m.GetParameters().Length >= 4);
            var createArgs = create.GetParameters().Select(p => p.ParameterType == typeof(SqlErrorCollection) ? collection
                : p.ParameterType == typeof(string) ? "serverVersion"
                : p.ParameterType == typeof(Guid) ? Guid.NewGuid()
                : p.ParameterType == typeof(Exception) ? inner
                : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
            return (SqlException)create.Invoke(null, createArgs)!;
        }

        private static readonly SqlServerErrorClassifier Classifier = new();

        [Theory]
        [InlineData(2601, ConflictKind.Unique)]
        [InlineData(2627, ConflictKind.Unique)]
        [InlineData(547, ConflictKind.ForeignKey)]
        [InlineData(1205, ConflictKind.Aborted)]
        [InlineData(1222, ConflictKind.Aborted)]
        [InlineData(3960, ConflictKind.Aborted)]
        public void SqlServerErrors_2601_2627_547_1205_Classified(int number, ConflictKind kind)
        {
            var error = Sql(number, "failed");
            Assert.Equal(kind, Classifier.Classify(error)?.Kind);
            // However it is wrapped: a save, a query or a failed commit.
            Assert.Equal(kind, Classifier.Classify(new DbUpdateException("save failed", error))?.Kind);
            Assert.Equal(kind, Classifier.Classify(new InvalidOperationException("commit failed", error))?.Kind);
            Assert.Equal(kind, Classifier.Classify(new Juice.EF.TransactionCommitFailedException(Guid.NewGuid(), error))?.Kind);
        }

        [Fact]
        public void SqlServerErrors_LocalizedMessage_ConstraintFound()
        {
            // Not an English sentence: the name is found in whatever the server said.
            var unique = Sql(2601, $"Impossible d'insérer une clé en double dans l'objet 'notifications.applications' avec l'index unique '{Constraints.ApplicationKey}'.");
            var foreign = Sql(547, $"L'instruction INSERT est en conflit avec la contrainte FOREIGN KEY \"{Constraints.RequestApplicationTenant}\". Le conflit s'est produit.");
            Assert.Equal(new DbConflict(ConflictKind.Unique, Constraints.ApplicationKey), Classifier.Classify(unique));
            Assert.Equal(new DbConflict(ConflictKind.ForeignKey, Constraints.RequestApplicationTenant), Classifier.Classify(foreign));
        }

        [Fact]
        public void SqlServerErrors_PrefixName_LongestWins()
        {
            // A message can hold more than one of the model's names (a table's name in it is an index's too): the longest is the constraint, in any
            // order, and a shorter name alone is still found.
            var (shorter, longer) = (Constraints.ApplicationKey, Constraints.RequestIdempotencyKey);
            Assert.True(longer.Length > shorter.Length);
            Assert.Equal(longer, Classifier.Classify(Sql(2601, $"object '{shorter}' with unique index '{longer}'"))?.Constraint);
            Assert.Equal(longer, Classifier.Classify(Sql(2601, $"object '{longer}' with unique index '{shorter}'"))?.Constraint);
            Assert.Equal(shorter, Classifier.Classify(Sql(2601, $"duplicate key for '{shorter}'"))?.Constraint);
            // A name that merely starts with one of the model's is that one's: the model's name is inside the message.
            Assert.Equal(Constraints.ApplicationKey, Classifier.Classify(Sql(2601, $"duplicate key for '{Constraints.ApplicationKey}_2'"))?.Constraint);
        }

        [Fact]
        public void SqlServerErrors_NoName_KindOnly()
        {
            Assert.Equal(new DbConflict(ConflictKind.Unique, null), Classifier.Classify(Sql(2627, "Violation of UNIQUE KEY constraint 'something_else'.")));
            Assert.Equal(new DbConflict(ConflictKind.ForeignKey, null), Classifier.Classify(Sql(547, "conflicted with the FOREIGN KEY constraint \"fk_not_ours\".")));
        }

        [Fact]
        public void SqlServerErrors_ACheck_IsNotAReference_AsOnPostgres()
            => Assert.Null(Classifier.Classify(Sql(547, $"The UPDATE statement conflicted with the CHECK constraint \"{SqlServerModel.HoldCheck}\".")));

        [Theory]
        [InlineData(515)]   // NULL into a NOT NULL column
        [InlineData(8152)]  // string or binary data would be truncated
        public void SqlServerErrors_AnythingElse_IsNotAConflict(int number)
            => Assert.Null(Classifier.Classify(Sql(number, "failed")));

        [Fact]
        public void SqlServerErrors_ConcurrencyException_RowGone_AnythingUnknown_Null()
        {
            Assert.Equal(ConflictKind.RowGone, Classifier.Classify(new DbUpdateConcurrencyException("0 rows"))?.Kind);
            Assert.Null(Classifier.Classify(new InvalidOperationException("not a database error")));
        }

        [Theory]
        [InlineData(53, true)]     // the server can't be reached
        [InlineData(10054, true)]  // the connection was reset
        [InlineData(40613, true)]  // Azure SQL: database not available
        [InlineData(1205, false)]  // a deadlock is the work colliding with other work
        [InlineData(-2, false)]    // a command timeout is the work's own
        [InlineData(547, false)]
        public void SqlServerErrors_ConnectionFailure_OnlyWhenTheConnectionFailed(int number, bool connection)
        {
            Assert.Equal(connection, Classifier.IsConnectionFailure(Sql(number, "failed")));
            Assert.Equal(connection, Classifier.IsConnectionFailure(new InvalidOperationException("step", Sql(number, "failed"))));
        }

        [Theory]
        [InlineData(10061)] // connection refused
        [InlineData(11001)] // host not found
        [InlineData(53)]
        public void SqlServerErrors_ServerUnreachableWhileOpening_IsAConnectionFailure(int number)
            => Assert.True(Classifier.IsConnectionFailure(Sql(number, "A network-related or instance-specific error occurred while establishing a connection to SQL Server.")));

        [Fact]
        public void SqlServerErrors_ConnectTimeout_IsAConnectionFailure_CommandTimeout_IsNot()
        {
            // Both are -2: the one raised while opening is the connection's (as PostgreSQL's "Failed to connect"), the one on a running statement the work's.
            var connect = Sql(-2, "Connection Timeout Expired.  The timeout period elapsed while attempting to consume the pre-login handshake acknowledgement.");
            var command = Sql(-2, "Execution Timeout Expired.  The timeout period elapsed prior to completion of the operation or the server is not responding.");
            Assert.True(Classifier.IsConnectionFailure(connect));
            Assert.True(Classifier.IsConnectionFailure(new InvalidOperationException("step", connect)));
            Assert.False(Classifier.IsConnectionFailure(command));
            Assert.False(Classifier.IsConnectionFailure(new InvalidOperationException("step", command)));
        }

        [Fact]
        public void SqlServerErrors_TimeoutStacks_OnlyAnOpenIsAConnectTimeout()
        {
            const string onError = """
                   at Microsoft.Data.SqlClient.SqlInternalConnection.OnError(SqlException exception, Boolean breakConnection, Action`1 wrapCloseInAction)
                   at Microsoft.Data.SqlClient.TdsParser.ThrowExceptionAndWarning(TdsParserStateObject stateObj, SqlCommand command, Boolean callerHasConnectionLock, Boolean asyncClose)
                """;
            var open = onError + """

                   at Microsoft.Data.SqlClient.SqlInternalConnectionTds.AttemptOneLogin(ServerInfo serverInfo, String newPassword)
                   at Microsoft.Data.SqlClient.SqlInternalConnectionTds..ctor(DbConnectionPoolIdentity identity, SqlConnectionString connectionOptions)
                   at Microsoft.Data.SqlClient.SqlConnectionFactory.CreateConnection(DbConnectionOptions options)
                   at Microsoft.Data.SqlClient.SqlConnection.TryOpen(TaskCompletionSource`1 retry, SqlConnectionOverrides overrides)
                   at Microsoft.Data.SqlClient.SqlConnection.OpenAsync(CancellationToken cancellationToken)
                """;
            var pool = onError + """

                   at Microsoft.Data.ProviderBase.DbConnectionPool.WaitForPendingOpen()
                """;
            var sync = onError + """

                   at Microsoft.Data.SqlClient.TdsParserStateObject.ReadSniSyncOverAsync()
                   at Microsoft.Data.SqlClient.SqlDataReader.Read()
                   at Microsoft.EntityFrameworkCore.Query.Internal.SingleQueryingEnumerable`1.Enumerator.MoveNext()
                """;
            var execute = sync + """

                   at Microsoft.Data.SqlClient.SqlCommand.ExecuteReader(CommandBehavior behavior)
                """;
            Assert.True(SqlServerErrorClassifier.IsOpenStack(open));
            Assert.True(SqlServerErrorClassifier.IsOpenStack(pool));
            Assert.False(SqlServerErrorClassifier.IsOpenStack(onError)); // every -2 passes through the internal connection's OnError
            Assert.False(SqlServerErrorClassifier.IsOpenStack(sync));    // a reader's synchronous Read timing out
            Assert.False(SqlServerErrorClassifier.IsOpenStack(execute)); // a command's execution timing out
            Assert.False(SqlServerErrorClassifier.IsOpenStack(null));
        }

        [Fact]
        public void SqlServerErrors_PoolExhausted_IsAConnectionFailure()
        {
            var pool = new InvalidOperationException("Timeout expired.  The timeout period elapsed prior to obtaining a connection from the pool.  This may have occurred because all pooled connections were in use and max pool size was reached.");
            Assert.True(Classifier.IsConnectionFailure(pool));
            Assert.True(Classifier.IsConnectionFailure(new DbUpdateException("save failed", pool)));
            Assert.False(Classifier.IsConnectionFailure(new InvalidOperationException("Sequence contains no elements")));
        }

        [Fact]
        public void SqlServerErrors_RegisteredWithDbConflicts_AfterThePostgresOne()
        {
            DbConflicts.Register(new SqlServerErrorClassifier());
            DbConflicts.Register(new SqlServerErrorClassifier()); // idempotent per type
            Assert.Equal(ConflictKind.Unique, DbConflicts.Classify(Sql(2601, "failed"))?.Kind);
            Assert.True(DbConflicts.IsConnectionFailure(Sql(53, "failed")));
            Assert.Equal(ConflictKind.Aborted, DbConflicts.Classify(new SqlServerLockDeadlockException("victim"))?.Kind);
        }
    }
}
