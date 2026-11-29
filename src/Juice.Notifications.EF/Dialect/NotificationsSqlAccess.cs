using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Data.Dialect
{
    public static class NotificationsSqlAccess
    {
        /// <summary>
        /// The database's statements for this context: <see cref="INotificationsSql"/> as the host registered it (<c>AddPostgresClaimStore</c>,
        /// the provider's <c>AddServices</c>). The context must come from the host's container, as every one of the pipeline does.
        /// </summary>
        public static INotificationsSql Sql(this DbContext db)
        {
            var provider = db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;
            return provider?.GetService<INotificationsSql>()
                ?? throw new InvalidOperationException(
                    "No INotificationsSql is registered for this context: register the database's services (AddPostgresClaimStore(), or INotificationsDatabase.AddServices) in the container the context comes from.");
        }
    }
}
