using Juice.Notifications.Data.Dialect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// A container holds one database's services (design D17): the claim store, the statements and the error classifiers all belong to it. Another
    /// database's in the same container (<c>AddPostgresClaimStore()</c> beside <c>UseSqlServer()</c>) would run its statements on this one's
    /// context, so it is refused, naming both, when the services are added and, for a factory registration whose type isn't known until it is
    /// built, when the host starts.
    /// </summary>
    public static class SqlServerProviderMix
    {
        public const string Other = "PostgreSQL";
        public const string OtherNamespace = "Juice.Notifications.Data.PostgreSQL.";

        private static readonly Type[] Parts = [typeof(IClaimStore), typeof(INotificationsSql), typeof(IDbErrorClassifier)];

        public static string Message(string implementation)
            => $"The notifications services of {SqlServerNotificationsDatabase.Instance.Name} and {Other} are both registered ({implementation}): a host uses one database. "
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

        /// <summary>Throws when what the container builds for the claim store, statements or a classifier is the other database's.</summary>
        public static void Verify(IServiceProvider services)
        {
            using var scope = services.CreateScope();
            var built = new List<object?>();
            foreach (var part in Parts)
            {
                try
                {
                    built.AddRange(scope.ServiceProvider.GetServices(part));
                }
                catch (InvalidOperationException)
                {
                    // A service that can't be built here (its own dependencies missing) isn't this check's to report.
                }
            }
            if (built.FirstOrDefault(o => o?.GetType().FullName?.StartsWith(OtherNamespace, StringComparison.Ordinal) == true) is { } mixed)
            {
                throw new InvalidOperationException(Message(mixed.GetType().FullName!));
            }
        }
    }

    /// <summary>Starts first and refuses the host when the container's services are another database's as well (<see cref="SqlServerProviderMix"/>).</summary>
    public sealed class SqlServerProviderCheck(IServiceProvider services) : IHostedLifecycleService
    {
        public Task StartingAsync(CancellationToken cancellationToken)
        {
            SqlServerProviderMix.Verify(services);
            return Task.CompletedTask;
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
