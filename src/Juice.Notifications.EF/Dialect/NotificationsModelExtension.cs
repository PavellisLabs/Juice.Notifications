using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Data.Dialect
{
    /// <summary>
    /// The model hook: a provider's <c>Configure</c> adds this to the options, and <see cref="NotificationsDbContext"/> calls
    /// <paramref name="Adapt"/> last when it is there. PostgreSQL adds none, so its model is unchanged. The extension's
    /// service-provider hash is its <paramref name="Provider"/>, so each provider gets its own internal service provider and with it its own
    /// model cache: a model adapted for one provider is never served to another.
    /// </summary>
    public sealed class NotificationsModelExtension(string Provider, Action<ModelBuilder> Adapt) : IDbContextOptionsExtension
    {
        public string Provider { get; } = Provider;

        public Action<ModelBuilder> Adapt { get; } = Adapt;

        public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

        public void ApplyServices(IServiceCollection services)
        {
        }

        public void Validate(IDbContextOptions options)
        {
        }

        private sealed class ExtensionInfo(NotificationsModelExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            private string ProviderName => ((NotificationsModelExtension)Extension).Provider;

            public override bool IsDatabaseProvider => false;

            public override string LogFragment => $"NotificationsModel={ProviderName} ";

            public override int GetServiceProviderHashCode() => ProviderName.GetHashCode(StringComparison.Ordinal);

            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other)
                => other is ExtensionInfo o && o.ProviderName == ProviderName;

            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
                => debugInfo["NotificationsModel:Provider"] = ProviderName;
        }
    }
}
