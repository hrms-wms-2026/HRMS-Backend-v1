using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.MilestoneProgress;

/// <summary>
/// Settings → Reports → Milestone progress: one row per milestone of the projects the viewer is a member of whose dates
/// overlap the range, plus every Draft milestone (drafts have no dates yet). Statuses (MilestoneProgressFilters keys)
/// keep draft / active / complete / achieved milestones (any match; none means every milestone), and running_late
/// further keeps Active milestones whose end date has passed.
/// </summary>
public sealed record GetMilestoneProgressReportQuery(
    DateOnly From, DateOnly To, Guid? ProjectId, string? Search,
    IReadOnlyList<string>? Statuses = null, int? PreviewLimit = null)
    : IRequest<Result<MilestoneProgressReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (MilestoneProgressReportColumns.All); empty means every column, and project + milestone are always kept.
/// </summary>
public sealed record ExportMilestoneProgressReportQuery(
    DateOnly From, DateOnly To, Guid? ProjectId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Statuses = null)
    : IRequest<Result<ReportFile>>;

public static class MilestoneProgressFilters
{
    public const string Draft = "draft";
    public const string Active = "active";
    public const string Complete = "complete";
    public const string Achieved = "achieved";
    public const string RunningLate = "running_late";

    public static readonly IReadOnlyList<string> Statuses = [Draft, Active, Complete, Achieved];
    public static readonly IReadOnlyList<string> All = [Draft, Active, Complete, Achieved, RunningLate];
}

/// <summary>"Today" and dates are the legal entity's (Timezone).</summary>
public sealed record MilestoneProgressReportResponse(
    DateOnly From,
    DateOnly To,
    string Timezone,
    IReadOnlyList<MilestoneProgressReportRow> Rows,
    int TotalCount,
    IReadOnlyList<MilestoneProgressReportOption> Projects,
    MilestoneProgressReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One milestone. StatusKey is draft / active / complete / achieved. PercentDone is null without tasks. OverdueTasks are
/// open tasks whose due date is before today. DaysLeft is set for Active milestones with an end date: days from today
/// to the end date, negative once it has passed (RunningLate). FinishedOn is the day it was completed (or achieved)
/// and Delivery says whether that was on or before the end date ("On time" / "Late"). TasksAddedAfterStart counts tasks
/// still in the milestone that were added after it started.
/// </summary>
public sealed record MilestoneProgressReportRow(
    Guid MilestoneId,
    Guid ProjectId,
    string Project,
    string Milestone,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string StatusKey,
    string Status,
    int TasksDone,
    int TasksTotal,
    decimal? PercentDone,
    int OverdueTasks,
    int? DaysLeft,
    bool RunningLate,
    decimal HoursLogged,
    DateOnly? FinishedOn,
    string? Delivery,
    string? Goal,
    string? CreatedBy,
    int? TasksAddedAfterStart);

/// <summary>PercentDone is over every task of the listed milestones (null when they have none).</summary>
public sealed record MilestoneProgressReportTotals(
    int Milestones, int Draft, int Active, int Complete, int Achieved, int RunningLate,
    int TasksDone, int TasksTotal, decimal? PercentDone, decimal HoursLogged);

public sealed record MilestoneProgressReportOption(Guid Id, string Name);
