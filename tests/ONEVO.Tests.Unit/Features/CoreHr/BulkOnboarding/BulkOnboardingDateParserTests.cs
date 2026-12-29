using System.Globalization;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using Xunit;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

public class BulkOnboardingDateParserTests
{
    [Theory]
    [InlineData("2026-12-03", 2026, 12, 3)]
    [InlineData("2026-1-5", 2026, 1, 5)]
    [InlineData("2026/12/03", 2026, 12, 3)]
    [InlineData("12/3/2026", 2026, 12, 3)]
    [InlineData("1/15/2026", 2026, 1, 15)]
    [InlineData("01/15/2026", 2026, 1, 15)]
    [InlineData("  2026-12-03 ", 2026, 12, 3)]
    public void TryParse_AcceptedFormats_ReadsTheSameDate(string raw, int year, int month, int day)
    {
        Assert.True(BulkOnboardingDateParser.TryParse(raw, out var date));
        Assert.Equal(new DateOnly(year, month, day), date);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("15/1/2026")]
    [InlineData("2026-13-01")]
    [InlineData("3 Dec 2026")]
    [InlineData("12/3/2026 00:00")]
    public void TryParse_OtherInput_IsRejected(string? raw)
    {
        Assert.False(BulkOnboardingDateParser.TryParse(raw, out _));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    [InlineData("de-DE")]
    public void TryParse_DoesNotDependOnTheServerCulture(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);
            Assert.True(BulkOnboardingDateParser.TryParse("12/3/2026", out var date));
            Assert.Equal(new DateOnly(2026, 12, 3), date);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Format_WritesYearMonthDay()
    {
        Assert.Equal("2026-12-03", BulkOnboardingDateParser.Format(new DateTime(2026, 12, 3, 9, 30, 0)));
    }
}
