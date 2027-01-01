using ONEVO.Infrastructure.Services.CoreHr.BulkOnboarding;
using ONEVO.Infrastructure.Services.SharedPlatform.Jobs;
using Xunit;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

public sealed class BulkOnboardingBatchProcessorTests
{
    /// <summary>A server that dies keeps its lease until it expires, and every import stands still until then.</summary>
    [Fact]
    public void LeaseOfAStoppedServer_ExpiresWithinMinutes() =>
        Assert.True(BulkOnboardingBatchProcessor.Schedule.TimeLimit + ExclusiveJobRunner.LeaseMargin <= TimeSpan.FromMinutes(10));
}
