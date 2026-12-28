using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.MilestoneProgress;

/// <summary>The milestone progress columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class MilestoneProgressReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<MilestoneProgressReportRow>> All =
    [
        new("project", "Project", r => r.Project),
        new("milestone", "Milestone", r => r.Milestone),
        new("startDate", "Start", r => r.StartDate),
        new("endDate", "End", r => r.EndDate),
        new("status", "Status", r => r.Status),
        new("tasksDone", "Tasks done", r => r.TasksDone),
        new("tasksTotal", "Tasks", r => r.TasksTotal),
        new("percentDone", "% done", r => r.PercentDone),
        new("overdueTasks", "Overdue tasks", r => r.OverdueTasks),
        new("daysLeft", "Days left", r => r.DaysLeft),
        new("hoursLogged", "Hours logged", r => r.HoursLogged),
        new("finishedOn", "Finished", r => r.FinishedOn),
        new("delivery", "On time", r => r.Delivery ?? string.Empty),
        new("goal", "Goal", r => r.Goal ?? string.Empty),
        new("createdBy", "Created by", r => r.CreatedBy ?? string.Empty),
        new("tasksAddedAfterStart", "Added after start", r => r.TasksAddedAfterStart),
    ];

    /// <summary>Always written, so every row says which milestone it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["project", "milestone"];

    public static IReadOnlyList<ReportColumn<MilestoneProgressReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        MilestoneProgressReportResponse report, IReadOnlyList<ReportColumn<MilestoneProgressReportRow>> columns)
    {
        var t = report.Totals;
        return ReportFileWriter.Xlsx("Milestone progress", report.Rows, columns,
        [
            ("Report", "Milestone progress"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Dates", $"Today and finish days in {report.Timezone}"),
            ("Milestones", t.Milestones),
            ("Active", t.Active),
            ("Running late", t.RunningLate),
            ("Tasks done", t.TasksDone),
            ("Tasks", t.TasksTotal),
            ("% done", (object?)t.PercentDone ?? string.Empty),
            ("Hours logged", t.HoursLogged),
            ("Note", "Milestones of the projects you are a member of. Drafts have no dates yet, so they are listed "
                + "whatever the range. Hours logged are all clocked time on the milestone's tasks, by anyone."),
        ], FileBaseName(report));
    }

    public static ReportFile Csv(
        MilestoneProgressReportResponse report, IReadOnlyList<ReportColumn<MilestoneProgressReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(MilestoneProgressReportResponse report) =>
        $"milestone-progress-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
