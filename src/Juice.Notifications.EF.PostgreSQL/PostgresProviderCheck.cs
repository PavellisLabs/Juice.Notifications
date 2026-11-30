using Juice.Notifications.Data.Dialect;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Data.PostgreSQL
{
    /// <summary>
    /// A container holds one database's services (design D17): the claim store, the statements and the error classifiers all belong to it. Another
    /// database's in the same container (<c>AddPostgresClaimStore()</c> beside <c>UseSqlServer()</c>) would run its statements on this one's
    /// context, so it is refused, naming both. PostgreSQL's registrations are pinned to what they were before the second database
    /// (the baseline tests), so only registrations by type or instance are checked here; a factory is checked by the SQL Server side's start check.
    /// </summary>
    public static class PostgresProviderMix
    {
        public const string Other = "SQL Server";
        public const string OtherNamespace = "Juice.Notifications.Data.SqlServer.";

        private static readonly Type[] Parts = [typeof(IClaimStore), typeof(INotificationsSql), typeof(IDbErrorClassifier)];

        public static string Message(string implementation)
            => $"The notifications services of {PostgresNotificationsDatabase.ProviderName} and {Other} are both registered ({implementation}): a host uses one database. "
                + "Remove the other database's registration (AddPostgresClaimStore() or UseSqlServer()).";

        /// <summary>Throws when the other database's claim store, statements or classifier are registered by type or instance.</summary>
        public static void Refuse(IServiceCollection services)
        {
            foreach (var descriptor in services)
            {
                var type = descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType();
                if (Parts.Contains(descriptor.ServiceType) && type?.FullName?.StartsWith(OtherNamespace, StringComparison.Ordinal) == true)
                {
                    throw new InvalidOperationException(Message(type.FullName));
                }
            }
        }
    }
}
