using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Data.Dialect
{
    /// <summary>One per database provider (design D17): how the context is configured and which services run on it.</summary>
    public interface INotificationsDatabase
    {
        /// <summary><c>PostgreSQL</c> or <c>SqlServer</c>: the value of <c>Database:Provider</c>.</summary>
        string Name { get; }

        void Configure(DbContextOptionsBuilder options, string connectionString, string? migrationsAssembly = null);

        /// <summary>On a connection the host owns. A connection of another provider's type throws, naming both types.</summary>
        void Configure(DbContextOptionsBuilder options, DbConnection hostConnection, string? migrationsAssembly = null);

        /// <summary>Registers (TryAdd) <see cref="IClaimStore"/> and <see cref="INotificationsSql"/>, and this provider's <see cref="IDbErrorClassifier"/>.</summary>
        void AddServices(IServiceCollection services);
    }

    /// <summary>Picks the provider from <c>Database:Provider</c> of the pipeline's configuration section.</summary>
    public static class NotificationsDatabaseChoice
    {
        /// <summary>
        /// Missing or empty: the first of <paramref name="known"/> (PostgreSQL). The value is trimmed (a trailing <c>\r</c> too) and compared
        /// ignoring case. An unknown value, or one with control characters, throws at start, listing the known names and echoing the value
        /// escaped and cut to 64 characters.
        /// </summary>
        public static INotificationsDatabase Resolve(IConfiguration section, params INotificationsDatabase[] known)
        {
            if (known.Length == 0)
            {
                throw new ArgumentException("At least one database is known.", nameof(known));
            }
            var value = section["Database:Provider"];
            if (string.IsNullOrWhiteSpace(value))
            {
                return known[0];
            }
            var name = value.Trim();
            if (!name.Any(char.IsControl))
            {
                foreach (var database in known)
                {
                    if (string.Equals(database.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return database;
                    }
                }
            }
            throw new InvalidOperationException(
                $"Database:Provider '{Echo(value)}' is not known. Known: {string.Join(", ", known.Select(k => k.Name))}.");
        }

        private static string Echo(string value)
        {
            var cut = value.Length > 64 ? value[..64] : value;
            var escaped = new System.Text.StringBuilder();
            foreach (var c in cut)
            {
                escaped.Append(char.IsControl(c) ? $"\\u{(int)c:x4}" : c.ToString());
            }
            return escaped.ToString();
        }
    }
}
