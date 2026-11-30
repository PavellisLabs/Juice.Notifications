using System.Data.Common;
using Juice.Notifications.Data.Dialect;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.SqlServer.Infrastructure.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// The pipeline on SQL Server 2022 (compatibility 160) or Azure SQL Database (design D17, phase 4b): the context configured for it, the
    /// model adapted, and the services that run on it. The database must have <c>READ_COMMITTED_SNAPSHOT</c> on: the host checks it at start and
    /// refuses to run without it (<see cref="ReadCommittedSnapshotCheck"/>).
    /// </summary>
    public sealed class SqlServerNotificationsDatabase : INotificationsDatabase
    {
        public static SqlServerNotificationsDatabase Instance { get; } = new();

        /// <summary>Where the migrations are: the assembly of this provider.</summary>
        public const string MigrationsAssembly = "Juice.Notifications.EF.SqlServer";

        private SqlServerNotificationsDatabase()
        {
        }

        public string Name => "SqlServer";

        public void Configure(DbContextOptionsBuilder options, string connectionString, string? migrationsAssembly = null)
            // No MARS (MultipleActiveResultSets): the full suite runs without it, it makes no storm faster, and with it EF can't use savepoints.
            => Apply(options.UseSqlServer(connectionString, sql => Sql(sql, migrationsAssembly)));

        public void Configure(DbContextOptionsBuilder options, DbConnection hostConnection, string? migrationsAssembly = null)
        {
            if (hostConnection is not SqlConnection connection)
            {
                throw new InvalidOperationException(
                    $"The host's connection is a {hostConnection.GetType().FullName}, but the {Name} provider needs a {typeof(SqlConnection).FullName}.");
            }
            Apply(options.UseSqlServer(connection, sql => Sql(sql, migrationsAssembly)));
        }

        public void AddServices(IServiceCollection services)
        {
            // A host that added PostgreSQL's services first (AddPostgresClaimStore, then this) gets this database's: the PostgreSQL claim store and
            // statements would be on a SQL Server context. A host's own registrations (other types) are left alone.
            const string PostgresNamespace = "Juice.Notifications.Data.PostgreSQL.";
            for (var i = services.Count - 1; i >= 0; i--)
            {
                var type = services[i].ImplementationType ?? services[i].ImplementationInstance?.GetType();
                if (type?.FullName?.StartsWith(PostgresNamespace, StringComparison.Ordinal) == true
                    && (services[i].ServiceType == typeof(IClaimStore) || services[i].ServiceType == typeof(INotificationsSql)))
                {
                    services.RemoveAt(i);
                }
            }
            DbConflicts.Register(new SqlServerErrorClassifier());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IDbErrorClassifier, SqlServerErrorClassifier>());
            services.TryAddScoped<IClaimStore, SqlServerClaimStore>();
            services.TryAddSingleton<INotificationsSql, SqlServerSql>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ReadCommittedSnapshotCheck>());
        }

        private static void Sql(Microsoft.EntityFrameworkCore.Infrastructure.SqlServerDbContextOptionsBuilder sql, string? migrationsAssembly)
        {
            // Its own history table, in its own schema (as PostgreSQL's): a host's migrations and these never meet.
            sql.MigrationsHistoryTable("__ef_migrations_history", NotificationsDbContext.Schema);
            sql.MigrationsAssembly(migrationsAssembly ?? MigrationsAssembly);
            // SQL Server 2022 (owner decision 3): Math.Max and Math.Min are GREATEST and LEAST, IS DISTINCT FROM is there.
            sql.UseCompatibilityLevel(160);
        }

        private static void Apply(DbContextOptionsBuilder options)
        {
            options.UseSnakeCaseNamingConvention();
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new SqlServerCollateExtension());
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new NotificationsModelExtension(Instance.Name, SqlServerModel.Adapt));
        }
    }

    /// <summary>
    /// Refuses to start on a database without <c>READ_COMMITTED_SNAPSHOT</c> (owner decision 4). The pipeline's reads and its locking reads are
    /// built for row versioning: without it a plain read waits behind every write, and the stages stop for each other. The migration doesn't
    /// change database options, since the database may be the host's: whoever owns it turns the option on.
    /// </summary>
    public sealed class ReadCommittedSnapshotCheck(IServiceProvider services, ILogger<ReadCommittedSnapshotCheck> logger) : IHostedLifecycleService
    {
        public const string Message =
            "SQL Server database '{0}' must have READ_COMMITTED_SNAPSHOT on for Juice.Notifications: ALTER DATABASE [{0}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE.";

        public async Task StartingAsync(CancellationToken cancellationToken)
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetService<NotificationsDbContext>();
            if (db is null)
            {
                return;
            }
            string? database;
            bool? on;
            try
            {
                var connection = db.Database.GetDbConnection();
                var wasClosed = connection.State != System.Data.ConnectionState.Open;
                if (wasClosed)
                {
                    await connection.OpenAsync(cancellationToken);
                }
                try
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = "SELECT DB_NAME(), is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()";
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    if (await reader.ReadAsync(cancellationToken))
                    {
                        (database, on) = (reader.GetString(0), reader.GetBoolean(1));
                    }
                    else
                    {
                        (database, on) = (null, null);
                    }
                }
                finally
                {
                    if (wasClosed)
                    {
                        await connection.CloseAsync();
                    }
                }
            }
            catch (SqlException ex) when (ex.Number == 4060 && !cancellationToken.IsCancellationRequested)
            {
                // The database isn't there yet: the migration makes it, and checks the option before it makes anything else.
                logger.LogInformation("The database doesn't exist yet; READ_COMMITTED_SNAPSHOT is checked by its migration");
                return;
            }
            catch (Exception ex) when (ex is DbException && !cancellationToken.IsCancellationRequested)
            {
                // Fail fast (owner decision 4): a database whose option can't be read isn't one to start on.
                throw new InvalidOperationException("The READ_COMMITTED_SNAPSHOT setting of the notifications database couldn't be read, so the host doesn't start: "
                    + ex.Message, ex);
            }
            if (on != true)
            {
                throw new InvalidOperationException(string.Format(Message, database ?? "(unknown)"));
            }
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
