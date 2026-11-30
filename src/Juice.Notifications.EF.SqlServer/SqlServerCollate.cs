using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// <c>EF.Functions.Collate(x, "C")</c> is how the core says "in code point order" (a PostgreSQL collation, bytes of UTF-8). Here it is the binary
    /// collation <see cref="CodePoint"/>, which orders by UTF-16 code unit: the order C# mirrors with <c>StringComparer.Ordinal</c> (design D17, owner
    /// decision 2), and the same as code point order for everything but one case. A supplementary character (a surrogate pair, D800 to DFFF) sorts
    /// before U+E000 to U+FFFF here, and after it on PostgreSQL. Documented, and pinned by a test (<c>Collate_C_...</c>), not hidden.
    /// </summary>
    internal sealed class SqlServerCollateTranslator : IMethodCallTranslator
    {
        /// <summary>Binary by UTF-16 code unit: <c>StringComparer.Ordinal</c>'s order, which differs from code point order only for U+E000 to U+FFFF against supplementary characters.</summary>
        public const string CodePoint = "Latin1_General_100_BIN2";

        public SqlExpression? Translate(SqlExpression? instance, MethodInfo method, IReadOnlyList<SqlExpression> arguments, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
            => method.Name == nameof(RelationalDbFunctionsExtensions.Collate) && method.DeclaringType == typeof(RelationalDbFunctionsExtensions)
                && arguments is [_, var operand, SqlConstantExpression { Value: "C" }]
                    ? new CollateExpression(operand, CodePoint)
                    : null;
    }

    internal sealed class SqlServerCollatePlugin : IMethodCallTranslatorPlugin
    {
        public IEnumerable<IMethodCallTranslator> Translators { get; } = [new SqlServerCollateTranslator()];
    }

    /// <summary>Adds the translator to the context's internal services.</summary>
    internal sealed class SqlServerCollateExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

        public void ApplyServices(IServiceCollection services) => services.AddSingleton<IMethodCallTranslatorPlugin, SqlServerCollatePlugin>();

        public void Validate(IDbContextOptions options)
        {
        }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;

            public override string LogFragment => "SqlServerCollate ";

            public override int GetServiceProviderHashCode() => 17;

            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["SqlServerCollate"] = "1";
        }
    }
}
