using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// The PostgreSQL-shaped model, adapted for SQL Server (phase 4b). The tables, columns, keys, indexes and constraints keep their names; what
    /// changes is how a value is stored: <c>jsonb</c> is <c>nvarchar(max)</c>, a Guid is a <c>binary(16)</c> in RFC 4122 order
    /// (<see cref="SqlServerIds"/>), a time is written as UTC, a string compares case-sensitively (as PostgreSQL's does), and the correlation's
    /// <c>xmin</c> is a <c>rowversion</c>. The partial indexes and the check are written in T-SQL.
    /// </summary>
    public static class SqlServerModel
    {
        /// <summary>Case-sensitive, accent-sensitive, and code-point aware (supplementary characters compare as one): as near PostgreSQL's equality as a collation gets.</summary>
        public const string Collation = "Latin1_General_100_CS_AS_SC";

        /// <summary>The name of the check on a correlation's hold: both of its columns are set, or neither.</summary>
        public const string HoldCheck = "ck_correlations_hold";

        private static readonly ValueConverter<Guid, byte[]> GuidConverter = new(id => SqlServerIds.Param(id), bytes => SqlServerIds.Read(bytes));

        private static readonly ValueConverter<DateTimeOffset, DateTimeOffset> UtcConverter = new(v => v.ToUniversalTime(), v => v);

        /// <summary>The partial indexes' filters as the model writes them for PostgreSQL, and as T-SQL has them (no bare booleans, no <c>NOT IN</c>).</summary>
        private static readonly Dictionary<string, string> Filters = new(StringComparer.Ordinal)
        {
            ["failure_check_due AND " + RecipientPlanning.SettledSql]
                = "failure_check_due = 1 AND next_at IS NULL AND " + string.Join(" AND ", RecipientPlanning.StillPlannedNames.Select(n => $"outcome <> '{n}'")),
            ["failure_check_due"] = "failure_check_due = 1",
            ["status IN ('Pending', 'Sending', 'Retrying') AND NOT tenant_held"] = "status IN ('Pending', 'Sending', 'Retrying') AND tenant_held = 0",
            ["tenant_held AND status IN ('Pending', 'Sending', 'Retrying')"] = "tenant_held = 1 AND status IN ('Pending', 'Sending', 'Retrying')",
        };

        /// <summary>Filters that are the same in T-SQL.</summary>
        private static readonly System.Text.RegularExpressions.Regex Portable = new(
            @"^(\w+ IS (NOT )?NULL|\w+ = '\w+'|\w+ IN \('\w+'(, '\w+')*\)|step_failures > 0 AND next_at IS NOT NULL)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// Foreign keys that cascade on PostgreSQL and don't here: SQL Server refuses a table that can be reached from one row along two cascade paths
        /// (error 1785). A delivery item is deleted with its request, as before, by the other path (request, notification, recipient, item): the
        /// reference to the request stays a constraint, with the same name.
        /// </summary>
        private static readonly HashSet<(Type Dependent, Type Principal)> NoCascade =
        [
            (typeof(DeliveryItem), typeof(NotificationRequest)),
        ];

        /// <summary>The hook <see cref="NotificationsDbContext"/> calls last, with the model PostgreSQL's configuration made.</summary>
        public static void Adapt(ModelBuilder modelBuilder)
        {
            var model = modelBuilder.Model;
            foreach (var entity in model.GetEntityTypes())
            {
                if (entity.ClrType == typeof(Correlation))
                {
                    CorrelationVersion(modelBuilder);
                }
                foreach (var property in entity.GetProperties())
                {
                    Property(property);
                }
                foreach (var index in entity.GetDeclaredIndexes())
                {
                    Filter(modelBuilder, index);
                }
                foreach (var key in entity.GetDeclaredForeignKeys().Where(fk => fk.DeleteBehavior == DeleteBehavior.Cascade))
                {
                    if (NoCascade.Contains((entity.ClrType, key.PrincipalEntityType.ClrType)))
                    {
                        key.DeleteBehavior = DeleteBehavior.NoAction;
                    }
                }
                foreach (var check in entity.GetCheckConstraints().ToList())
                {
                    if (check.Name == HoldCheck)
                    {
                        entity.RemoveCheckConstraint(check.Name);
                        entity.AddCheckConstraint(HoldCheck, "(held_at IS NULL AND hold_reason IS NULL) OR (held_at IS NOT NULL AND hold_reason IS NOT NULL)");
                    }
                }
            }
        }

        /// <summary>PostgreSQL's <c>xmin</c> fences a correlation: here a <c>rowversion</c> column in its place, which the entity doesn't carry.</summary>
        private static void CorrelationVersion(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Correlation>(e =>
            {
                e.Ignore(x => x.Version);
                e.Property<byte[]>("RowVersion").IsRowVersion();
            });

        private static void Property(IMutableProperty property)
        {
            var clr = (property.GetValueConverter()?.ProviderClrType ?? property.ClrType);
            var type = Nullable.GetUnderlyingType(clr) ?? clr;
            if (property.GetColumnType() == "jsonb")
            {
                property.SetColumnType("nvarchar(max)");
            }
            if (type == typeof(Guid) && property.GetValueConverter() is null)
            {
                property.SetValueConverter(GuidConverter);
                property.SetColumnType("binary(16)");
                // Ids are made by the code (version 7), never by the database or a generator that would not.
                property.ValueGenerated = ValueGenerated.Never;
            }
            else if (type == typeof(DateTimeOffset) && property.GetValueConverter() is null)
            {
                property.SetValueConverter(UtcConverter);
            }
            else if (type == typeof(string) && property.GetCollation() is null)
            {
                property.SetCollation(Collation);
            }
        }

        private static void Filter(ModelBuilder modelBuilder, IMutableIndex index)
        {
            if (index.GetFilter() is not { } filter)
            {
                return;
            }
            if (ConventionFilter.IsMatch(filter))
            {
                // SQL Server's convention keeps a unique index from treating nulls as equal (PostgreSQL's unique does not) by leaving out the null
                // rows. An index the model says treats them as equal (Npgsql's NULLS NOT DISTINCT) is what SQL Server's unique index is without it.
                if (index.FindAnnotation("Npgsql:NullsDistinct")?.Value is false)
                {
                    modelBuilder.Entity(index.DeclaringEntityType.ClrType).HasIndex(index.Properties.Select(p => p.Name).ToArray()).HasFilter(null);
                }
            }
            else if (Filters.TryGetValue(filter, out var rewritten))
            {
                index.SetFilter(rewritten);
            }
            else if (!Portable.IsMatch(filter) && !IsProviderFilter(index))
            {
                throw new InvalidOperationException($"The index filter '{filter}' on {index.DeclaringEntityType.DisplayName()} has no T-SQL form: add it to {nameof(SqlServerModel)}.");
            }
        }

        private static readonly System.Text.RegularExpressions.Regex ConventionFilter = new(
            @"^\[\w+\] IS NOT NULL( AND \[\w+\] IS NOT NULL)*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>The outbox's own filters (written for SQL Server, rewritten to snake_case for PostgreSQL) and the ones SQL Server's convention adds.</summary>
        private static bool IsProviderFilter(IMutableIndex index)
            => index.DeclaringEntityType.ClrType.Namespace?.StartsWith("Juice.Messaging", StringComparison.Ordinal) == true;
    }
}
