using Juice.Notifications.Admin;

namespace Juice.Notifications.Tests
{
    public class NotificationsJsonTests
    {
        // Results.Json sets TypeInfoResolver on options that are not read-only yet: two first answers at once threw
        // "This JsonSerializerOptions instance is read-only" when the other had already serialized (EmbeddedInboxTests, 13 Dec 2026).
        [Fact]
        public void The_shared_options_are_read_only_from_the_start()
            => Assert.True(NotificationsJson.Options.IsReadOnly);
    }
}
