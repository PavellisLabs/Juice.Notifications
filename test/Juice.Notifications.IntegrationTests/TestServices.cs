using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.IntegrationTests
{
    public static class TestServices
    {
        /// <summary>
        /// The claim store and statements of the database this run is on (<see cref="LocalStack.Database"/>). Tests that build their own container
        /// keep calling this name: in this namespace it takes the place of the PostgreSQL-only extension, so one line serves both providers.
        /// </summary>
        public static IServiceCollection AddPostgresClaimStore(this IServiceCollection services)
        {
            LocalStack.Database.AddServices(services);
            return services;
        }
    }
}
