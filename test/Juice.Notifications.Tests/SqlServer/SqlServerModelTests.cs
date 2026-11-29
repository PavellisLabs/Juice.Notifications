using Juice.Notifications.Data;
using Juice.Notifications.Data.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Juice.Notifications.Tests.SqlServer
{
    /// <summary>The SQL Server model, offline: no server is needed to build it, and CI checks that it and its migration agree (phase 4b).</summary>
    public sealed class SqlServerModelTests
    {
        private static NotificationsDbContext SqlServer()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            SqlServerNotificationsDatabase.Instance.Configure(options, "Server=127.0.0.1,1;Database=none;User Id=x;Password=x");
            return new NotificationsDbContext(options.Options);
        }

        private static NotificationsDbContext Postgres()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            NotificationsDbContext.Configure(options, "Host=127.0.0.1;Database=none");
            return new NotificationsDbContext(options.Options);
        }

        /// <summary>PostgreSQL (Npgsql) cuts a name over 63 characters to 62; SQL Server keeps it whole (its limit is 128): the same name, as far as PostgreSQL has it.</summary>
        private static string? Cut(string? name) => name is { Length: > 63 } ? name[..62] : name;

        private static IRelationalModel Relational(NotificationsDbContext db) => db.GetService<IDesignTimeModel>().Model.GetRelationalModel();

        [Fact]
        public void SqlServerModel_NoPendingChanges()
        {
            // Every model change needs a migration in both providers' projects: this fails when the SQL Server one is missing.
            using var db = SqlServer();
            Assert.False(db.Database.HasPendingModelChanges(), "The model changed since the SqlServerBaseline snapshot: add a migration to Juice.Notifications.EF.SqlServer.");
        }

        [Fact]
        public void SqlServerModel_SameTablesColumnsKeysIndexAndConstraintNames_AsPostgres()
        {
            using var sql = SqlServer();
            using var pg = Postgres();
            var (a, b) = (Relational(pg), Relational(sql));

            Assert.Equal(a.Tables.Select(t => $"{t.Schema}.{t.Name}").Order(), b.Tables.Select(t => $"{t.Schema}.{t.Name}").Order());
            foreach (var table in a.Tables)
            {
                var other = b.FindTable(table.Name, table.Schema)!;
                // The only column difference: the correlation's row version (PostgreSQL's xmin; SQL Server's rowversion).
                var columns = table.Columns.Select(c => c.Name).Order().ToList();
                var otherColumns = other.Columns.Select(c => c.Name).Order().ToList();
                if (table.Name == "correlations")
                {
                    columns = [.. columns.Where(c => c != "xmin" && c != "version")];
                    otherColumns = [.. otherColumns.Where(c => c != "row_version")];
                }
                Assert.Equal(columns, otherColumns);
                Assert.Equal(table.PrimaryKey?.Name, Cut(other.PrimaryKey?.Name));
                Assert.Equal(table.PrimaryKey?.Columns.Select(c => c.Name), other.PrimaryKey?.Columns.Select(c => c.Name));
                Assert.Equal(table.UniqueConstraints.Select(u => u.Name).Order(), other.UniqueConstraints.Select(u => Cut(u.Name)).Order());
                Assert.Equal(table.Indexes.Select(i => i.Name).Order(), other.Indexes.Select(i => Cut(i.Name)).Order());
                Assert.Equal(table.Indexes.OrderBy(i => Cut(i.Name), StringComparer.Ordinal).Select(i => (i.IsUnique, string.Join(",", i.Columns.Select(c => c.Name)))),
                    other.Indexes.OrderBy(i => Cut(i.Name), StringComparer.Ordinal).Select(i => (i.IsUnique, string.Join(",", i.Columns.Select(c => c.Name)))));
                Assert.Equal(table.ForeignKeyConstraints.Select(f => f.Name).Order(), other.ForeignKeyConstraints.Select(f => Cut(f.Name)).Order());
                Assert.Equal(table.ForeignKeyConstraints.OrderBy(f => Cut(f.Name), StringComparer.Ordinal).Select(f => string.Join(",", f.Columns.Select(c => c.Name)) + ">" + f.PrincipalTable.Name),
                    other.ForeignKeyConstraints.OrderBy(f => Cut(f.Name), StringComparer.Ordinal).Select(f => string.Join(",", f.Columns.Select(c => c.Name)) + ">" + f.PrincipalTable.Name));
                Assert.Equal(table.CheckConstraints.Select(c => c.Name).Order(), other.CheckConstraints.Select(c => Cut(c.Name)).Order());
                // Nullability is the model's, not the provider's.
                foreach (var column in table.Columns.Where(c => other.FindColumn(c.Name) is not null))
                {
                    Assert.Equal(column.IsNullable, other.FindColumn(column.Name)!.IsNullable);
                }
            }
        }

        [Fact]
        public void SqlServerModel_TheOnlyTypeDifferences_AreTheListedMappings()
        {
            using var sql = SqlServer();
            var model = Relational(sql);
            foreach (var table in model.Tables)
            {
                foreach (var column in table.Columns)
                {
                    var type = column.StoreType;
                    var clr = column.PropertyMappings.First().Property.ClrType;
                    var provider = column.PropertyMappings.First().Property.GetValueConverter()?.ProviderClrType ?? clr;
                    var underlying = Nullable.GetUnderlyingType(provider) ?? provider;
                    if (underlying == typeof(Guid) || column.PropertyMappings.First().Property.GetValueConverter()?.ModelClrType == typeof(Guid)
                        || (Nullable.GetUnderlyingType(clr) ?? clr) == typeof(Guid))
                    {
                        Assert.Equal("binary(16)", type);
                    }
                    Assert.DoesNotContain("jsonb", type, StringComparison.Ordinal);
                    Assert.DoesNotContain("uuid", type, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("uniqueidentifier", type, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("timestamp with", type, StringComparison.OrdinalIgnoreCase);
                    if (underlying == typeof(string) && type.StartsWith("nvarchar", StringComparison.Ordinal))
                    {
                        Assert.Equal(SqlServerModel.Collation, column.PropertyMappings.First().Property.GetCollation());
                    }
                }
            }
        }

        [Fact]
        public void SqlServerModel_Filters_AreTSql_NoBareBooleansAndNoNotIn()
        {
            using var sql = SqlServer();
            foreach (var index in Relational(sql).Tables.SelectMany(t => t.Indexes).Where(i => i.Filter is not null))
            {
                Assert.DoesNotContain(" NOT IN", index.Filter!, StringComparison.Ordinal);
                Assert.DoesNotContain("NOT tenant_held", index.Filter!, StringComparison.Ordinal);
                Assert.DoesNotMatch(@"(^|AND |OR )(failure_check_due|tenant_held)( |$)(?!=)", index.Filter!);
            }
        }

        [Fact]
        public void SqlServerModel_TemplateIndex_TreatsNullsAsEqual_ButABrokerUserDoesNot()
        {
            using var sql = SqlServer();
            var model = Relational(sql);
            // The default template (no tenant) and each tenant's override are one row per version: the unique index has no filter, so NULL equals NULL.
            Assert.Null(model.FindTable("templates", "notifications")!.Indexes.Single(i => i.IsUnique && i.Columns.Any(c => c.Name == "tenant_id")).Filter);
            // As on PostgreSQL, applications without a broker user don't collide.
            Assert.Equal("[broker_user] IS NOT NULL", model.FindTable("applications", "notifications")!.Indexes.Single(i => i.Name == Constraints.ApplicationBrokerUser).Filter);
        }

        [Fact]
        public void SqlServerModel_CorrelationVersion_IsARowVersion_NotThePostgresColumn()
        {
            using var sql = SqlServer();
            var table = Relational(sql).FindTable("correlations", "notifications")!;
            Assert.Null(table.FindColumn("version"));
            Assert.Equal("rowversion", table.FindColumn("row_version")!.StoreType);
            Assert.True(table.FindColumn("row_version")!.PropertyMappings.First().Property.IsConcurrencyToken);
            Assert.Equal("(held_at IS NULL AND hold_reason IS NULL) OR (held_at IS NOT NULL AND hold_reason IS NOT NULL)",
                table.CheckConstraints.Single(c => c.Name == SqlServerModel.HoldCheck).Sql);
        }

        [Fact]
        public void SqlServerModel_DeliveryItemsRequestReference_IsAConstraint_NotACascade()
        {
            // SQL Server refuses two cascade paths (a request reaches its delivery items directly and through its recipients).
            using var sql = SqlServer();
            var item = sql.Model.FindEntityType(typeof(DeliveryItem))!;
            var toRequest = item.GetForeignKeys().Single(f => f.PrincipalEntityType.ClrType == typeof(NotificationRequest));
            Assert.Equal(DeleteBehavior.NoAction, toRequest.DeleteBehavior);
        }

        [Fact]
        public void SqlServerModel_PostgresModel_Unchanged_NoGuidConverterOrCollation()
        {
            using var pg = Postgres();
            Assert.All(pg.GetService<IDesignTimeModel>().Model.GetEntityTypes().SelectMany(e => e.GetProperties()), p =>
            {
                Assert.Null(p.GetCollation());
                Assert.NotEqual("binary(16)", p.GetColumnType());
            });
        }
    }
}
