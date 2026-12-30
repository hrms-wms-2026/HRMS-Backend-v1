using FluentAssertions;
using Microsoft.AspNetCore.Http;
using ONEVO.Api.Middleware;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Api.Middleware;

public sealed class CorrelationIdMiddlewareTests
{
    private const string Header = "X-Correlation-Id";

    [Theory]
    [InlineData("0b9f3c1e-7f55-4a53-9d0c-0d6c2f0c5b11")]
    [InlineData("test-correlation-401")]
    [InlineData("svc:job_7.retry")]
    public async Task AShortPlainId_IsKept(string id)
        => (await RunAsync(id)).Should().Be(id);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two words")]
    [InlineData("line\nbreak")]
    [InlineData("<script>")]
    [InlineData("naïve")]
    public async Task AMissingOrUnsafeId_IsReplaced(string? id)
        => Guid.TryParse(await RunAsync(id), out _).Should().BeTrue();

    [Fact]
    public async Task LengthLimit_IsTheAuditColumnLength()
    {
        var longest = new string('a', CorrelationIdMiddleware.MaxLength);

        (await RunAsync(longest)).Should().Be(longest);
        Guid.TryParse(await RunAsync(longest + "a"), out _).Should().BeTrue();
    }

    private static async Task<string> RunAsync(string? inbound)
    {
        var context = new DefaultHttpContext();
        if (inbound is not null)
            context.Request.Headers[Header] = inbound;

        await new CorrelationIdMiddleware(_ => Task.CompletedTask).InvokeAsync(context);

        var item = context.Items[Header].Should().BeOfType<string>().Subject;
        context.Response.Headers[Header].ToString().Should().Be(item);
        return item;
    }
}
