using Juice.Notifications.Api.Contracts;
using Juice.Notifications.Embedded;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Tests
{
    /// <summary>M57 N1: an embedded host chooses its admin pages from the ones its mode has.</summary>
    public sealed class EmbeddedAdminPagesOptionsTests
    {
        private static NotificationsEmbeddedOptions Options(Action<List<string>>? pages = null)
        {
            var o = new NotificationsEmbeddedOptions
            {
                ConnectionString = "Host=localhost;Database=none", TenantId = Guid.Parse("0193f0aa-0000-7000-8000-0000000b5701"), ApplicationKey = "host",
                ApplicationName = "The host",
            };
            pages?.Invoke(o.AdminPages);
            return o;
        }

        [Fact]
        public void Embedded_DefaultPages_AreTheModesPages_AndNoProblem()
        {
            Assert.Equal(AdminPages.Embedded, new NotificationsEmbeddedOptions().AdminPages);
            Assert.Null(NotificationsEmbeddedRegistration.Problem(Options()));
        }

        [Fact]
        public void Embedded_PagesWithoutEscalation_AreAccepted()
        {
            Assert.Null(NotificationsEmbeddedRegistration.Problem(Options(p => p.Remove(AdminPages.EscalationPolicies))));
        }

        [Theory]
        [InlineData("subscribers")]
        [InlineData("applications")]
        [InlineData("no-such-page")]
        public void Embedded_PageTheModeLacks_RefusedAtStart_NamingIt(string page)
        {
            Assert.Contains(page, NotificationsEmbeddedRegistration.Problem(Options(p => p.Add(page))));

            var refused = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddJuiceNotificationsEmbedded(new ConfigurationBuilder().Build(), o =>
            {
                o.ConnectionString = "Host=localhost;Database=none";
                o.TenantId = Guid.NewGuid();
                o.ApplicationKey = "host";
                o.ApplicationName = "The host";
                o.AdminPages.Add(page);
            }));
            Assert.Contains(page, refused.Message);
        }

        [Fact]
        public void Embedded_NoPages_IsRefused_BecauseAnEmptyAccessAnswerMeansAnOlderServer()
        {
            Assert.Contains("AdminPages", NotificationsEmbeddedRegistration.Problem(Options(p => p.Clear())));
        }

        [Fact]
        public void Embedded_PagesAreOfferedInMenuOrder_WhateverOrderTheHostListsThem()
        {
            Assert.Equal([AdminPages.Overview, AdminPages.Settings], NotificationsEmbeddedRegistration.Offered([AdminPages.Settings, AdminPages.Overview, AdminPages.Settings]));
        }
    }
}
