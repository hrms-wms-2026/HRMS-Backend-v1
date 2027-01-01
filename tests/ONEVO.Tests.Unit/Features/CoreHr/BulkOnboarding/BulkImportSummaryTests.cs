using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using Xunit;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

public sealed class BulkImportSummaryTests
{
    [Fact]
    public void Sentence_LeavesOutWhatDidNotHappen() =>
        Assert.Equal("Onboarded 2 employees and published 1 organization change",
            BulkImportSummary.Sentence(("onboarded", 2, "employee"), ("updated", 0, "employee"), ("published", 1, "organization change")));

    [Fact]
    public void Sentence_ListsThreeThings() =>
        Assert.Equal("Confirmed 1 new employee, 2 employee updates and 3 organization changes",
            BulkImportSummary.Sentence(("confirmed", 1, "new employee"), ("", 2, "employee update"), ("", 3, "organization change")));

    [Fact]
    public void Sentence_NothingHappened_IsNull() => Assert.Null(BulkImportSummary.Sentence(("updated", 0, "employee")));
}
