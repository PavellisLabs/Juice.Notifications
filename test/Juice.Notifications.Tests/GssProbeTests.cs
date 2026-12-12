using Juice.Notifications.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;

namespace Juice.Notifications.Tests
{
    /// <summary>#104: the context's connections skip Npgsql's GSS encryption probe, unless the connection string asks for it.</summary>
    public class GssProbeTests
    {
        [Theory]
        [InlineData("Host=db;Database=n;Username=u;Password=p", GssEncryptionMode.Disable)]
        [InlineData("Host=db;Database=n;Username=u;Password=p;GSS Encryption Mode=Require", GssEncryptionMode.Require)]
        [InlineData("Host=db;Database=n;Username=u;Password=p;gssencryptionmode=prefer", GssEncryptionMode.Prefer)]
        public void The_context_connects_without_the_probe_unless_the_string_sets_it(string connectionString, GssEncryptionMode expected)
        {
            var options = new DbContextOptionsBuilder();
            NotificationsDbContext.Configure(options, connectionString);

            var used = new NpgsqlConnectionStringBuilder(RelationalOptionsExtension.Extract(options.Options).ConnectionString);
            Assert.Equal(expected, used.GssEncryptionMode);
            Assert.Equal(("db", "n", "u", "p"), (used.Host, used.Database, used.Username, used.Password));
        }
    }
}
