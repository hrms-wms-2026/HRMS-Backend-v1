using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using ONEVO.Infrastructure.Persistence.Rls;
using ONEVO.Infrastructure.Services.SharedPlatform.Retention;
using Xunit;

namespace ONEVO.Tests.Unit.Infrastructure.Retention;

/// <summary>Task 30: the retention rules match the periods Dabi approved (DEC-143) and never touch kept records.</summary>
public class RetentionRulesTests
{
    [Theory]
    [InlineData("monitoring_snapshots", 90)]
    [InlineData("biometric_attempts", 90)]
    [InlineData("monitoring_notifications", 90)]
    [InlineData("activity_daily_summaries", 760)]
    [InlineData("resolved_alerts", 395)]
    [InlineData("presence_sessions", 395)]
    [InlineData("agent_commands", 30)]
    [InlineData("planned_task_blocks", 395)]
    [InlineData("notification_deliveries", 30)]
    [InlineData("notifications_read", 90)]
    [InlineData("notifications_unread", 180)]
    [InlineData("inbox_decision_journal", 395)]
    [InlineData("calendar_reminders_sent", 30)]
    [InlineData("expired_sessions", 30)]
    [InlineData("one_time_codes", 7)]
    public void Default_days_match_the_approved_periods(string group, int days)
    {
        RetentionRules.All.Where(r => r.Group == group).Should().NotBeEmpty()
            .And.OnlyContain(r => r.DefaultDays == days);
    }

    [Theory]
    [InlineData("activity_snapshots")]
    [InlineData("app_usage_snapshots")]
    [InlineData("device_state_snapshots")]
    [InlineData("notifications")]
    [InlineData("sessions")]
    [InlineData("refresh_tokens")]
    [InlineData("mfa_challenges")]
    public void The_growing_tables_have_a_rule(string table)
    {
        RetentionRules.All.Should().Contain(r => r.Table == table);
    }

    [Theory]
    // Legal and audit records (DEC-143): kept, never purged by the app.
    [InlineData("platform_audit_logs")]
    [InlineData("audit_logs")]
    [InlineData("platform_auth_events")]
    [InlineData("billing_audit_logs")]
    [InlineData("rate_limit_setting_changes")]
    [InlineData("permission_changes")]
    [InlineData("attendance_records")]
    [InlineData("break_records")]
    [InlineData("leave_requests")]
    [InlineData("leave_balance_audits")]
    [InlineData("conversation_messages")]
    [InlineData("task_clocking_sessions")]
    // Rows that point at stored files: purging them needs the file deleted too (follow-up).
    [InlineData("face_verification_attempts")]
    [InlineData("monitoring_face_scans")]
    [InlineData("file_upload_reservations")]
    public void Kept_tables_are_never_purged(string table)
    {
        RetentionRules.All.Should().NotContain(r => r.Table == table);
    }

    [Fact]
    public void Every_rule_names_a_table_under_rls_or_a_known_platform_table()
    {
        foreach (var rule in RetentionRules.All)
        {
            if (rule.HasTenantId)
                RlsTableRegistry.Tables.Should().ContainKey(rule.Table, $"{rule.Table} is tenant data and must be under RLS");
            else
                RlsTableRegistry.Tables.Should().NotContainKey(rule.Table, $"{rule.Table} is marked as tenant-less");
        }
    }

    [Fact]
    public void Identifiers_are_plain_names_and_every_filter_uses_the_cutoff()
    {
        var name = new Regex("^[a-z_]+$");
        foreach (var rule in RetentionRules.All)
        {
            name.IsMatch(rule.Table).Should().BeTrue(rule.Table);
            name.IsMatch(rule.Group).Should().BeTrue(rule.Group);
            rule.Where.Should().Contain("@cutoff", rule.Table);
            rule.Where.Should().NotContain(";", rule.Table);
        }
    }

    [Fact]
    public void Deliveries_are_purged_before_the_notifications_they_point_at()
    {
        var order = RetentionRules.All.Select(r => r.Table).ToList();
        order.IndexOf("notification_deliveries").Should().BeLessThan(order.IndexOf("notifications"));
    }

    [Fact]
    public void Days_come_from_settings_and_zero_turns_a_group_off()
    {
        var rule = RetentionRules.All.First(r => r.Group == "monitoring_snapshots");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Retention:monitoring_snapshots:Days"] = "30",
            ["Retention:one_time_codes:Days"] = "0",
        }).Build();

        RetentionRules.DaysFor(rule, configuration).Should().Be(30);
        RetentionRules.DaysFor(RetentionRules.All.First(r => r.Group == "one_time_codes"), configuration).Should().Be(0);
        RetentionRules.DaysFor(RetentionRules.All.First(r => r.Group == "expired_sessions"), configuration).Should().Be(30);
    }
}
