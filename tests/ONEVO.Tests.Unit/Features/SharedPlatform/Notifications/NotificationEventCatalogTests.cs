using System.Text.RegularExpressions;
using FluentAssertions;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Domain.Features.Monitoring.Notifications.Entities;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Infrastructure.Persistence.Seeders;
using Xunit;

namespace ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;

public class NotificationEventCatalogTests
{
    private static readonly Regex Placeholder = new(@"\{\{(\w+)\}\}", RegexOptions.Compiled);

    [Fact]
    public void EventKeys_AreUnique()
    {
        NotificationEventCatalog.All.Select(e => e.Key).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void EveryVisibleEvent_HasASettingsGroup()
    {
        NotificationEventCatalog.All.Where(e => !e.Hidden).Should().AllSatisfy(e =>
        {
            e.Group.Should().NotBeNullOrWhiteSpace(e.Key);
            e.GroupLabel.Should().NotBeNullOrWhiteSpace(e.Key);
        });
    }

    [Fact]
    public void EventsOfOneGroup_AgreeOnEverythingTheSharedRowShows()
    {
        // One settings row is shown and saved for the whole group, so its events must behave the same.
        foreach (var group in NotificationEventCatalog.All.Where(e => !e.Hidden).GroupBy(e => e.Group))
        {
            var first = group.First();
            group.Should().AllSatisfy(e =>
            {
                e.GroupLabel.Should().Be(first.GroupLabel, group.Key);
                e.Module.Should().Be(first.Module, group.Key);
                e.SupportedChannels.Should().Be(first.SupportedChannels, group.Key);
                e.RequiredChannels.Should().Be(first.RequiredChannels, group.Key);
                e.DefaultChannels.Should().Be(first.DefaultChannels, group.Key);
                e.OrchestratorOwned.Should().Be(first.OrchestratorOwned, group.Key);
                e.SendsOwnEmail.Should().Be(first.SendsOwnEmail, group.Key);
            });
        }
    }

    [Fact]
    public void HiddenEvents_AreTheProducerlessAndTechnicalOnes()
    {
        var hidden = NotificationEventCatalog.All.Where(e => e.Hidden).Select(e => e.Key).ToList();

        hidden.Should().Contain(["work_task_creation_request_created", "work_objective_edit_request_decided",
            "calendar_connection_failed", "calendar_event_meeting_cancel_failed"]);
        hidden.Should().NotContain(["work_project_member_invited", "leave_request_submitted", "calendar_connection_reauth_required"]);
    }

    [Fact]
    public void CalendarReconnect_RequiresEmail()
    {
        var reconnect = NotificationEventCatalog.Get("calendar_connection_reauth_required");

        reconnect.RequiredChannels.Should().Be(NotificationChannels.Email);
        reconnect.Supports(NotificationChannels.Email).Should().BeTrue();
    }

    [Theory]
    [InlineData(NotificationEventCatalog.LeaveRequestSubmittedEventKey)]
    [InlineData(NotificationEventCatalog.OnboardingPositionApprovalRequestedEventKey)]
    [InlineData(NotificationEventCatalog.OnboardingSeatIncreaseRequestedEventKey)]
    public void InboxApprovalEvents_GoThroughTheOrchestrator_SoTheyReachTheBell(string key)
    {
        var definition = NotificationEventCatalog.Get(key);

        definition.OrchestratorOwned.Should().BeTrue();
        definition.DefaultChannels.Should().Be(NotificationChannels.InApp | NotificationChannels.Tray | NotificationChannels.WebPush);
        definition.Hidden.Should().BeFalse();
    }

    [Fact]
    public void AlwaysSentEmails_IncludeTheEmployeeInvitation()
    {
        NotificationEventCatalog.AlwaysSentEmails.Select(e => e.Key).Should().OnlyHaveUniqueItems()
            .And.Contain("employee_invite");
    }

    [Fact]
    public void EverySeededTemplateCode_IsRegistered()
    {
        var seeded = NotificationTemplateSeeder.DefaultTemplates().Select(t => t.Code);

        seeded.Should().AllSatisfy(code => NotificationEventCatalog.IsRegistered(code).Should().BeTrue(code));
    }

    [Fact]
    public void EveryMonitoringNotificationType_IsRegistered()
    {
        foreach (var type in Enum.GetValues<NotificationType>())
            NotificationEventCatalog.IsRegistered(NotificationEventCatalog.MonitoringEventKey(type)).Should().BeTrue(type.ToString());
    }

    [Fact]
    public void DefaultAndRequiredChannels_AreSubsetsOfSupportedChannels()
    {
        foreach (var e in NotificationEventCatalog.All)
        {
            (e.DefaultChannels & ~e.SupportedChannels).Should().Be(NotificationChannels.None, e.Key);
            (e.RequiredChannels & ~e.SupportedChannels).Should().Be(NotificationChannels.None, e.Key);
            e.SupportedChannels.Should().NotBe(NotificationChannels.None, e.Key);
        }
    }

    [Fact]
    public void RecipientRulesAndActionKeys_AreExplicitlyRegistered()
    {
        foreach (var e in NotificationEventCatalog.All)
        {
            e.AllowedRecipientRules.Should().NotBeEmpty(e.Key);
            e.AllowedActionKeys.Should().NotBeEmpty(e.Key);
            e.AllowedActionKeys.Should().BeSubsetOf(NotificationActionKeys.All, e.Key);
        }
    }

    [Fact]
    public void SeededTemplatePlaceholders_AreAllowedVariables()
    {
        foreach (var template in NotificationTemplateSeeder.DefaultTemplates())
        {
            var definition = NotificationEventCatalog.Get(template.Code);
            var used = Placeholder.Matches(template.InAppTitleTemplate + template.InAppBodyTemplate)
                .Select(m => m.Groups[1].Value).Distinct();
            used.Should().BeSubsetOf(definition.AllowedVariables.Select(v => v.Key), template.Code);
        }
    }

    [Fact]
    public void UnknownEvent_FailsValidation()
    {
        NotificationEventCatalog.IsRegistered("not_a_real_event").Should().BeFalse();
        NotificationEventCatalog.TryGet("not_a_real_event", out _).Should().BeFalse();
        var act = () => NotificationEventCatalog.Get("not_a_real_event");
        act.Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void FirstSliceEvent_SupportsEveryChannel_AllButEmailByDefault()
    {
        var e = NotificationEventCatalog.Get(NotificationEventCatalog.FirstSliceEventKey);

        e.Module.Should().Be("work_management");
        e.OrchestratorOwned.Should().BeTrue();
        e.SupportedChannels.Should().Be(NotificationChannels.InApp | NotificationChannels.Email | NotificationChannels.Tray | NotificationChannels.WebPush);
        e.DefaultChannels.Should().Be(NotificationChannels.InApp | NotificationChannels.Tray | NotificationChannels.WebPush);
    }

    [Theory]
    [InlineData("leave_request_next_approval_required", true)]
    [InlineData("attendance_correction_request_created", true)]
    [InlineData("work_project_member_invited", true)]
    [InlineData("conversation_member_added", true)]
    [InlineData("calendar_event_participant_added", true)]
    [InlineData("conversation_mentioned", false)] // the chat message itself alerts the tray
    [InlineData("work_activity_recorded", false)]
    [InlineData("leave_request_approved", false)]
    public void RequestsAndInvitations_PopUpOnTheTrayByDefault_TheRestDoNot(string key, bool tray)
    {
        NotificationEventCatalog.Get(key).DefaultChannels.HasFlag(NotificationChannels.Tray).Should().Be(tray);
        NotificationEventCatalog.Get(key).DefaultChannels.HasFlag(NotificationChannels.WebPush).Should().Be(tray);
    }

    [Fact]
    public void ChatMessages_ArePopupsOnly_AndExpireSoon()
    {
        var e = NotificationEventCatalog.Get(NotificationEventCatalog.ConversationMessageReceivedEventKey);

        e.SupportedChannels.Should().Be(NotificationChannels.Tray | NotificationChannels.WebPush);
        e.DefaultChannels.Should().Be(NotificationChannels.Tray | NotificationChannels.WebPush);
        e.OrchestratorOwned.Should().BeTrue();
        e.Hidden.Should().BeFalse();
        e.PopupLifetime.Should().BeLessThan(TimeSpan.FromHours(1));
    }

    [Fact]
    public void LegacyOwnedEvents_OnlyAdvertiseTheChannelTheirProducerActuallyDelivers()
    {
        foreach (var e in NotificationEventCatalog.All.Where(e => !e.OrchestratorOwned))
            e.SupportedChannels.Should().Be(e.Key.StartsWith("monitoring_", StringComparison.Ordinal) ? NotificationChannels.Tray : NotificationChannels.InApp, e.Key);
    }
}
