using System.Globalization;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

/// <summary>Short text for a work schedule change, used in the employee's notification:
/// "09:00–17:00, Mon–Fri", "07:30–15:30, Mon, Wed, Fri", or "Company default hours".</summary>
public static class EmployeeWorkScheduleText
{
    public const string CompanyDefault = "Company default hours";

    private static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    public static string Describe(EmployeeWorkSchedule version)
    {
        if (version.UsesCompanyDefault || version.Start is null || version.End is null)
            return CompanyDefault;

        var hours = $"{Time(version.Start.Value)}–{Time(version.End.Value)}";
        var days = Days(AttendanceScheduleResolver.ParseWorkingDays(version.WorkingDays));
        return days.Length == 0 ? hours : $"{hours}, {days}";
    }

    /// <summary>Runs of three or more consecutive days become a range ("Thu–Sat"); shorter runs are listed.</summary>
    public static string Days(IEnumerable<int> isoDays)
    {
        var days = isoDays.Where(d => d is >= 1 and <= 7).Distinct().Order().ToList();
        var parts = new List<string>();
        var i = 0;
        while (i < days.Count)
        {
            var j = i;
            while (j + 1 < days.Count && days[j + 1] == days[j] + 1)
                j++;

            if (j - i >= 2)
                parts.Add($"{DayNames[days[i] - 1]}–{DayNames[days[j] - 1]}");
            else
                for (var k = i; k <= j; k++)
                    parts.Add(DayNames[days[k] - 1]);
            i = j + 1;
        }

        return string.Join(", ", parts);
    }

    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
