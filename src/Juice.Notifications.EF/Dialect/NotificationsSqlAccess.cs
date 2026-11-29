using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Data.Dialect
{
    public static class NotificationsSqlAccess
    {
        private const string NpgsqlProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";

        /// <summary>
        /// The database's statements for this context: <see cref="INotificationsSql"/> as the host registered it (<c>AddPostgresClaimStore</c>,
        /// the provider's <c>AddServices</c>). A PostgreSQL context that isn't in a container that has them (one made by hand, or a container
        /// that never registered the claim store) takes <see cref="Data.PostgreSQL.PostgresSql"/>, as before the dialect seam: PostgreSQL is the default.
        /// </summary>
        public static INotificationsSql Sql(this DbContext db)
        {
            var provider = db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;
            if (provider?.GetService<INotificationsSql>() is { } registered)
            {
                if (registered is IProviderBoundSql bound && bound.EfProviderName != db.Database.ProviderName)
                {
                    throw new InvalidOperationException(
                        $"The registered INotificationsSql ({registered.GetType().Name}) is written for {bound.EfProviderName}, but this context uses {db.Database.ProviderName}. "
                        + "Register the services of the database the context is configured for (INotificationsDatabase.AddServices) and not another's first.");
                }
                return registered;
            }
            return db.Database.ProviderName == NpgsqlProvider
                ? Data.PostgreSQL.PostgresSql.Instance
                : throw new InvalidOperationException(
                    "No INotificationsSql is registered for this context: register the database's services (INotificationsDatabase.AddServices) in the container the context comes from.");
        }
    }
}
