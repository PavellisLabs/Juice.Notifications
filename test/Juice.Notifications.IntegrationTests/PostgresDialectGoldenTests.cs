using System.Collections;
using System.Data.Common;
using System.Reflection;
using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// Holds PostgreSQL's statements to the text of release 0: each <see cref="INotificationsSql"/> method is called with recognizable values, and the
    /// command it sends (its text, and which argument fills each parameter, in order) is compared with the golden strings
    /// (<c>PostgresDialectGoldenTests.Golden.cs</c>, taken from the call sites of release 0). The statements run on a migrated scratch database, so a
    /// statement that is not valid SQL there fails here; one that fails on the made-up data (a foreign key, a cast) is expected.
    /// </summary>
    public sealed partial class PostgresDialectGoldenTests : IAsyncLifetime
    {
        private readonly ScratchDatabase _database = new();
        private readonly Recorder _recorder = new();
        private ServiceProvider? _services;

        public async ValueTask InitializeAsync()
        {
            await _database.InitializeAsync();
            if (!LocalStack.Available)
            {
                return;
            }
            await using (await _database.MigratedAsync())
            {
            }
            var services = new ServiceCollection();
            services.AddDbContext<NotificationsDbContext>(options =>
            {
                NotificationsDbContext.Configure(options, _database.ConnectionString);
                options.AddInterceptors(_recorder);
            });
            services.AddPostgresClaimStore();
            _services = services.BuildServiceProvider();
        }

        public async ValueTask DisposeAsync()
        {
            if (_services is not null)
            {
                await _services.DisposeAsync();
            }
            await _database.DisposeAsync();
        }

        private sealed record Sent(string Text, List<(string Name, object? Value)> Parameters);

        private sealed class Recorder : DbCommandInterceptor
        {
            private readonly List<Sent> _sent = [];

            public IReadOnlyList<Sent> Take()
            {
                lock (_sent)
                {
                    var taken = _sent.ToList();
                    _sent.Clear();
                    return taken;
                }
            }

            private void Record(DbCommand command)
            {
                lock (_sent)
                {
                    _sent.Add(new Sent(command.CommandText, command.Parameters.Cast<DbParameter>().Select(p => (p.ParameterName, (object?)p.Value)).ToList()));
                }
            }

            public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            {
                Record(command);
                return result;
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
                InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                Record(command);
                return ValueTask.FromResult(result);
            }

            public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
            {
                Record(command);
                return result;
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
                InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                Record(command);
                return ValueTask.FromResult(result);
            }

            public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
            {
                Record(command);
                return result;
            }

            public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
                InterceptionResult<object> result, CancellationToken cancellationToken = default)
            {
                Record(command);
                return ValueTask.FromResult(result);
            }
        }

        private static readonly DateTimeOffset Epoch = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

        /// <summary>A value no other argument of the call has (a batch size is 100, which the statements that spell it out show).</summary>
        private static object Sentinel(ParameterInfo parameter, int index)
        {
            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            if (type == typeof(Guid))
            {
                return new Guid(index + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);
            }
            if (type == typeof(string))
            {
                return parameter.Name == "settledPredicate" ? "next_at IS NULL AND outcome NOT IN ('a', 'b')" : $"s{index}";
            }
            if (type == typeof(int))
            {
                return parameter.Name == "batch" ? 100 : 1000 + index;
            }
            if (type == typeof(bool))
            {
                return true;
            }
            if (type == typeof(DateTimeOffset))
            {
                return Epoch.AddDays(index);
            }
            if (type == typeof(Guid[]))
            {
                return new[] { new Guid(index + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 2]) };
            }
            if (type == typeof(string[]) || type == typeof(string?[]))
            {
                return new[] { $"s{index}" };
            }
            if (type == typeof(int[]))
            {
                return new[] { 1000 + index };
            }
            if (type == typeof(bool[]))
            {
                return new[] { true };
            }
            throw new NotSupportedException($"{parameter.Name}: {parameter.ParameterType}");
        }

        private static bool Same(object? a, object? b) => a is null || b is null
            ? a is null && b is null
            : a is IEnumerable x && a is not string ? b is IEnumerable y && StructuralComparisons.StructuralEqualityComparer.Equals(ToArray(x), ToArray(y)) : a.Equals(b);

        private static string Flat(string text) => string.Join("\n", text.Split('\n').Select(l => l.TrimStart()));

        private static object?[] ToArray(IEnumerable items) => items.Cast<object?>().ToArray();

        [Fact]
        public async Task PostgresDialect_EveryStatement_TextEqualsRelease0()
        {
            LocalStack.RequirePostgres("the golden text is PostgreSQL's");
            var methods = typeof(INotificationsSql).GetMethods().Where(m => !m.IsSpecialName).ToList();
            Assert.Equal(Statements.Keys.Order(StringComparer.Ordinal), methods.Select(m => m.Name).Order(StringComparer.Ordinal));
            var sql = _services!.GetRequiredService<INotificationsSql>();
            Assert.IsType<PostgresSql>(sql);
            var failures = new List<string>();
            foreach (var method in methods)
            {
                var golden = Statements[method.Name];
                await using var scope = _services!.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
                var parameters = method.GetParameters();
                var named = new List<(string Name, object? Value)>();
                var arguments = new object?[parameters.Length];
                for (var i = 0; i < parameters.Length; i++)
                {
                    if (parameters[i].ParameterType == typeof(NotificationsDbContext))
                    {
                        arguments[i] = db;
                    }
                    else if (parameters[i].ParameterType == typeof(CancellationToken))
                    {
                        arguments[i] = CancellationToken.None;
                    }
                    else
                    {
                        arguments[i] = Sentinel(parameters[i], i);
                        named.Add((parameters[i].Name!, arguments[i]));
                    }
                }
                _recorder.Take();
                try
                {
                    var returned = method.Invoke(sql, arguments);
                    if (returned is Task task)
                    {
                        await task;
                    }
                }
                catch (Exception ex)
                {
                    var inner = (ex is TargetInvocationException { InnerException: { } i } ? i : ex);
                    // Made-up values fail on a cast or a key; a statement that doesn't parse, or names a table or column that isn't there, fails the test.
                    for (var e = inner; e is not null; e = e.InnerException)
                    {
                        if (e is PostgresException { SqlState: { } state } && state.StartsWith("42", StringComparison.Ordinal))
                        {
                            failures.Add($"{method.Name}: PostgreSQL rejected the statement: {e.Message}");
                        }
                    }
                }
                var sent = _recorder.Take();
                if (sent.Count != 1)
                {
                    failures.Add($"{method.Name}: {sent.Count} commands were sent, one expected");
                    continue;
                }
                var expected = named.FirstOrDefault(n => n.Name == "settledPredicate").Value is string predicate
                    ? golden.Text.Replace("{settledPredicate}", predicate, StringComparison.Ordinal)
                    : golden.Text;
                var text = sent[0].Text.Replace("\r\n", "\n", StringComparison.Ordinal);
                // A query EF composes (a Single) wraps the statement in a subquery, which indents it: the statement is in there, unchanged.
                if (text != expected && !Flat(text).Contains(Flat(expected), StringComparison.Ordinal))
                {
                    failures.Add($"{method.Name}: the text differs from release 0.\n--- release 0\n{expected}\n--- now\n{text}");
                    continue;
                }
                var filled = sent[0].Parameters.Select(p => named.FirstOrDefault(n => Same(n.Value, p.Value)).Name ?? "?" + p.Name).ToArray();
                if (!filled.SequenceEqual(golden.Args))
                {
                    failures.Add($"{method.Name}: parameters are filled by [{string.Join(", ", filled)}], release 0 had [{string.Join(", ", golden.Args)}]");
                }
            }
            Assert.True(failures.Count == 0, string.Join("\n\n", failures));
        }

        [Fact]
        public async Task PostgresDialect_Locks_KeepTodaysSpacesAndForms()
        {
            LocalStack.RequirePostgres("the lock forms are PostgreSQL's");
            await using var scope = _services!.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var locks = scope.ServiceProvider.GetRequiredService<INotificationsSql>().Locks;
            await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

            async Task<(string Text, object?[] Values)> Sent(Func<Task> take)
            {
                _recorder.Take();
                await take();
                var one = Assert.Single(_recorder.Take());
                return (one.Text, one.Parameters.Select(p => p.Value).ToArray());
            }

            var provisioning = await Sent(() => locks.LockAsync(db, LockSpace.Provisioning, "juice-notifications:provisioning", shared: false, CancellationToken.None));
            Assert.Equal("SELECT pg_advisory_xact_lock(hashtext('juice-notifications:provisioning'))", provisioning.Text);
            Assert.Empty(provisioning.Values);

            var shared = await Sent(() => locks.LockAsync(db, LockSpace.Catalog, "tenant", shared: true, CancellationToken.None));
            Assert.Equal("SELECT pg_advisory_xact_lock_shared(@p0, hashtext(@p1))", shared.Text);
            Assert.Equal(new object?[] { 0x1B0C, "tenant" }, shared.Values);

            var catalog = await Sent(() => locks.LockAsync(db, LockSpace.Catalog, "tenant", shared: false, CancellationToken.None));
            Assert.Equal("SELECT pg_advisory_xact_lock(@p0, hashtext(@p1))", catalog.Text);
            Assert.Equal(new object?[] { 0x1B0C, "tenant" }, catalog.Values);

            var throttle = await Sent(() => locks.LockAsync(db, LockSpace.Throttle, "k", shared: false, CancellationToken.None));
            Assert.Equal(new object?[] { 0x1B0D, "k" }, throttle.Values);

            var digest = await Sent(() => locks.LockAsync(db, LockSpace.Digest, "k", shared: false, CancellationToken.None));
            Assert.Equal("SELECT pg_advisory_xact_lock(@p0, hashtext(@p1))", digest.Text);
            Assert.Equal(new object?[] { 0x1B0E, "k" }, digest.Values);

            var synchronous = await Sent(() =>
            {
                locks.Lock(db, LockSpace.Digest, "k");
                return Task.CompletedTask;
            });
            Assert.Equal("SELECT pg_advisory_xact_lock(@p0, hashtext(@p1))", synchronous.Text);
            Assert.Equal(new object?[] { 0x1B0E, "k" }, synchronous.Values);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);

            await db.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
            try
            {
                var got = false;
                var tried = await Sent(async () => got = await locks.TryLockSessionAsync(db, "item", CancellationToken.None));
                Assert.True(got);
                Assert.Contains("SELECT pg_try_advisory_lock(hashtextextended(@p0, 0)) AS \"Value\"", tried.Text, StringComparison.Ordinal);
                Assert.Equal(new object?[] { "item" }, tried.Values);
                var released = await Sent(() => locks.ReleaseSessionAsync(db, "item"));
                Assert.Equal("SELECT pg_advisory_unlock(hashtextextended(@p0, 0))", released.Text);
                var all = await Sent(() => locks.ReleaseAllSessionAsync(db));
                Assert.Equal("SELECT pg_advisory_unlock_all()", all.Text);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}
