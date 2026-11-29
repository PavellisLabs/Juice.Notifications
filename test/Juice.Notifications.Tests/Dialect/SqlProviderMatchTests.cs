using System.Reflection;
using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Tests.Dialect
{
    /// <summary><c>db.Sql()</c> never runs one provider's statements on another provider's context.</summary>
    public sealed class SqlProviderMatchTests
    {
        public class FakeSql : DispatchProxy
        {
            public string Provider { get; set; } = "";

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
                => targetMethod?.Name == "get_EfProviderName" ? Provider : null;
        }

        private static ServiceProvider Services(INotificationsSql sql)
        {
            var services = new ServiceCollection();
            services.AddDbContext<NotificationsDbContext>(o => NotificationsDbContext.Configure(o, "Host=model-only;Database=none"));
            services.AddSingleton(sql);
            return services.BuildServiceProvider();
        }

        private static IProviderBoundSql Fake(string provider)
        {
            var proxy = DispatchProxy.Create<IProviderBoundSql, FakeSql>();
            ((FakeSql)(object)proxy).Provider = provider;
            return proxy;
        }

        [Fact]
        public void RegisteredSqlOfAnotherProvider_Throws_NamingBoth()
        {
            using var provider = Services(Fake("Microsoft.EntityFrameworkCore.SqlServer"));
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var ex = Assert.Throws<InvalidOperationException>(() => db.Sql());
            Assert.Contains("Microsoft.EntityFrameworkCore.SqlServer", ex.Message, StringComparison.Ordinal);
            Assert.Contains("Npgsql.EntityFrameworkCore.PostgreSQL", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void RegisteredSqlOfTheContextsProvider_IsUsed()
        {
            var fake = Fake("Npgsql.EntityFrameworkCore.PostgreSQL");
            using var provider = Services(fake);
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            Assert.Same(fake, db.Sql());
        }

        [Fact]
        public void PostgresPath_Unchanged_RegisteredOrFallback()
        {
            using var registered = Services(PostgresSql.Instance);
            using (var scope = registered.CreateScope())
            {
                Assert.Same(PostgresSql.Instance, scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Sql());
            }
            var services = new ServiceCollection();
            services.AddDbContext<NotificationsDbContext>(o => NotificationsDbContext.Configure(o, "Host=model-only;Database=none"));
            using var bare = services.BuildServiceProvider();
            using var bareScope = bare.CreateScope();
            Assert.Same(PostgresSql.Instance, bareScope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Sql());
        }
    }
}
