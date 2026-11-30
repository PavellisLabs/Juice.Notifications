using System.Text;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.SqlServer;

namespace Juice.Notifications.Tests.SqlServer
{
    public sealed class SqlServerLocksAndIdsTests
    {
        [Fact]
        public void SqlServerLocks_Resource_MixedCaseDistinct_EmptyKey_4000Chars_ControlChars_Markup_AlwaysUnder255()
        {
            var keys = new[]
            {
                "", "Ops", "OPS", "ops", new string('k', 4000), new string('é', 4000), "line\r\nbreak\0nul\u0007bell", "<script>alert('x')</script>", "'; DROP TABLE x;--",
                "😀 supplementary", "tenant:type:key", " lead", " nbsp",
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var space in Enum.GetValues<LockSpace>())
            {
                foreach (var key in keys)
                {
                    var resource = SqlServerLocks.Resource(space.ToString(), key);
                    Assert.True(resource.Length < 255, resource);
                    Assert.Matches("^jn:[a-z]+:[0-9a-f]{64}$", resource);
                    Assert.True(seen.Add(resource), $"{space} {key.Length} collided");
                }
            }
            Assert.Equal(SqlServerLocks.Resource("session", "item"), SqlServerLocks.Resource("session", "item"));
            Assert.NotEqual(SqlServerLocks.Resource("catalog", "k"), SqlServerLocks.Resource("throttle", "k"));
        }

        [Fact]
        public void SqlServerLocks_Resource_TrailingSpacesIgnored_AsTheServerComparesKeys()
        {
            // SQL Server's = ignores trailing spaces (and only spaces): a lock named by 'k ' must be the lock of 'k', or the count under it isn't guarded.
            Assert.Equal(SqlServerLocks.Resource("throttle", "k"), SqlServerLocks.Resource("throttle", "k "));
            Assert.Equal(SqlServerLocks.Resource("throttle", ""), SqlServerLocks.Resource("throttle", "   "));
            Assert.NotEqual(SqlServerLocks.Resource("throttle", "k"), SqlServerLocks.Resource("throttle", " k"));
            Assert.NotEqual(SqlServerLocks.Resource("throttle", "k"), SqlServerLocks.Resource("throttle", "k "));
            Assert.NotEqual(SqlServerLocks.Resource("throttle", "k"), SqlServerLocks.Resource("throttle", "k\t"));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1500)]
        [InlineData(40 * 24 * 3600 * 1000L)] // 40 days: past an int of milliseconds
        public void SqlServerClaims_Spans_AreMillisecondsInABigint(long milliseconds)
            => Assert.Equal(milliseconds, SqlServerClaimStore.Milliseconds("x", TimeSpan.FromMilliseconds(milliseconds)).Value);

        [Fact]
        public void SqlServerClaims_AnyLeaseOrBackoff_UpToTimeSpanMaxValue_FitsDateAddSeconds()
        {
            // DATEADD(SECOND, n, …) takes an int: a span of 68 to 100 years, or TimeSpan.MaxValue, must not overflow (error 8115) on every claim.
            foreach (var span in new[] { TimeSpan.FromDays(365 * 70), TimeSpan.FromDays(365 * 100), TimeSpan.MaxValue, TimeSpan.FromSeconds(-5) })
            {
                var milliseconds = (long)SqlServerClaimStore.Milliseconds("x", span).Value;
                Assert.InRange(milliseconds / 1000, 0, int.MaxValue);
                Assert.Equal(milliseconds % 1000, (int)(milliseconds % 1000));
            }
            Assert.Equal(SqlServerClaimStore.MaxMilliseconds, (long)SqlServerClaimStore.Milliseconds("x", TimeSpan.MaxValue).Value);
        }

        [Fact]
        public void SqlServerLocks_Resource_IsTheDocumentedForm()
        {
            var expected = "jn:digest:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("a:b")));
            Assert.Equal(expected, SqlServerLocks.Resource("Digest", "a:b"));
        }

        [Fact]
        public void SqlServerIds_BigEndian_OrderEqualsUuidV7TimeOrder()
        {
            var start = DateTimeOffset.UtcNow;
            var ids = Enumerable.Range(0, 200).Select(i => Guid.CreateVersion7(start.AddMilliseconds(i * 7))).ToList();
            var shuffled = ids.OrderBy(_ => Random.Shared.Next()).ToList();
            // Ordered as the column orders (byte by byte), they are in time order, as they are on PostgreSQL's uuid.
            var byBytes = shuffled.OrderBy(id => SqlServerIds.Param(id), Comparer<byte[]>.Create((x, y) => x.AsSpan().SequenceCompareTo(y))).ToList();
            Assert.Equal(ids, byBytes);
            Assert.Equal(ids.Select(id => id.ToString()), byBytes.Select(id => id.ToString()));
        }

        [Fact]
        public void SqlServerIds_RoundTrip_AndTheRfcBytes()
        {
            var id = Guid.Parse("0193f0aa-0000-7000-8000-0000000000a1");
            Assert.Equal(Convert.FromHexString("0193f0aa-0000-7000-8000-0000000000a1".Replace("-", "")), SqlServerIds.Param(id));
            Assert.Equal(id, SqlServerIds.Read(SqlServerIds.Param(id)));
            Assert.Equal("0193f0aa-0000-7000-8000-0000000000a1".Replace("-", ""), SqlServerIds.Hex(id));
            Assert.Null(SqlServerIds.ParamOrNull(null));
        }
    }
}
