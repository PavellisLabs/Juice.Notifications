using System.Text.Json;
using Juice.Notifications.Data;
using Juice.Notifications.Types;

namespace Juice.Notifications.Tests
{
    /// <summary>A type kept out of the inbox (#105): on unless declared off, and hashed only when off, so every earlier declaration hashes as it did.</summary>
    public sealed class TypeInboxTests
    {
        private static CheckedType Check(bool? inbox)
            => TypeRules.Check("app", new TypeDeclaration("app.thing", "Thing", "ops", null, null, null, null,
                JsonElement.Parse("""{ "type": "object" }"""), null, null, null, null) { Inbox = inbox },
                new ChannelRegistry([], BuiltInChannelFallback.Instance)).Type!;

        private static NotificationType Stored(bool inbox) => new()
        {
            Key = "app.thing", Name = "Thing", Category = "ops", DisplayGroup = "general", Inbox = inbox, Schema = """{"type":"object"}""", SchemaHash = "",
            Workflow = TypeRules.SendOnlyWorkflow, DeclarationHash = "",
        };

        [Fact]
        public void The_inbox_is_on_unless_declared_off_and_only_off_changes_the_hash()
        {
            Assert.True(Check(null).Inbox);
            Assert.True(Check(true).Inbox);
            Assert.False(Check(false).Inbox);
            Assert.Equal(Check(null).Hash(), Check(true).Hash());
            Assert.NotEqual(Check(null).Hash(), Check(false).Hash());
        }

        /// <summary>A stored version carries its inbox into the hash it is compared by, so re-declaring it adds no version.</summary>
        [Fact]
        public void A_stored_version_keeps_its_inbox_in_its_hash()
        {
            Assert.False(CheckedType.From(Stored(false), []).Inbox);
            Assert.NotEqual(CheckedType.From(Stored(true), []).Hash(), CheckedType.From(Stored(false), []).Hash());
        }
    }
}
