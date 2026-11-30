using System.Data.Common;
using Juice.Notifications.Data.Dialect;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Juice.Notifications.Data.PostgreSQL
{
    /// <summary>PostgreSQL, the default (design D17): the context as it has always been configured, the claim store and the statements behind <see cref="INotificationsSql"/>.</summary>
    public sealed class PostgresNotificationsDatabase : INotificationsDatabase
    {
        public const string ProviderName = "PostgreSQL";

        public const string MigrationsAssembly = "Juice.Notifications.EF.PostgreSQL";

        public static PostgresNotificationsDatabase Instance { get; } = new();

        public string Name => ProviderName;

        public void Configure(DbContextOptionsBuilder options, string connectionString, string? migrationsAssembly = null)
            => NotificationsDbContext.Configure(options, connectionString, migrationsAssembly ?? MigrationsAssembly);

        public void Configure(DbContextOptionsBuilder options, DbConnection hostConnection, string? migrationsAssembly = null)
        {
            if (hostConnection is not NpgsqlConnection)
            {
                throw new InvalidOperationException(
                    $"The host's connection is a {hostConnection.GetType().FullName}, but the notifications database is PostgreSQL and needs a {typeof(NpgsqlConnection).FullName}.");
            }
            NotificationsDbContext.Configure(options, hostConnection, migrationsAssembly ?? MigrationsAssembly);
        }

        public void AddServices(IServiceCollection services)
        {
            // Two databases' services in one container would mix one's claim store with the other's statements: refused, naming both, rather
            // than left to whichever was added last.
            PostgresProviderMix.Refuse(services);
            services.TryAddScoped<IClaimStore, PostgresClaimStore>();
            services.TryAddSingleton<INotificationsSql>(PostgresSql.Instance);
        }
    }
}
