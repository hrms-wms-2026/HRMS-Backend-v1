using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Projects.Queries.SearchProjectMemberCandidates;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement;

public class SearchProjectMemberCandidatesQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<ICallerIdentityResolver> _identity = new();
    private readonly Mock<IConversationPeopleDirectory> _directory = new();

    public SearchProjectMemberCandidatesQueryHandlerTests()
    {
        _currentUser.Setup(x => x.IsAuthenticated).Returns(true);
        _currentUser.Setup(x => x.TenantId).Returns(TenantId);
        _currentUser.Setup(x => x.UserId).Returns(Guid.NewGuid());
    }

    private SearchProjectMemberCandidatesQueryHandler Handler() => new(_currentUser.Object, _identity.Object, _directory.Object);

    [Fact]
    public async Task Lists_every_active_employee_in_the_tenant_not_a_capped_or_relationship_scoped_page()
    {
        // 120 people: more than the employee directory's old 50-person page, so "everyone" is really everyone.
        var ids = Enumerable.Range(0, 120).Select(_ => Guid.NewGuid()).ToList();
        _directory.Setup(d => d.SearchActiveAsync(TenantId, null, SearchProjectMemberCandidatesQueryHandler.MaxResults, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ids);
        _identity.Setup(x => x.ResolveIdentitiesByEmployeeIdAsync(TenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyList<Guid> list, CancellationToken _) =>
                list.ToDictionary(id => id, id => new EmployeeIdentityDto($"Person {ids.IndexOf(id)}", null)));

        var result = await Handler().Handle(new SearchProjectMemberCandidatesQuery(null), default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Select(p => p.EmployeeId).Should().Equal(ids);
        result.Value![0].Name.Should().Be("Person 0");
    }

    [Fact]
    public async Task Passes_the_trimmed_search_and_returns_name_and_avatar()
    {
        var priya = Guid.NewGuid();
        var avatar = Guid.NewGuid();
        _directory.Setup(d => d.SearchActiveAsync(TenantId, "pri", SearchProjectMemberCandidatesQueryHandler.MaxResults, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { priya });
        _identity.Setup(x => x.ResolveIdentitiesByEmployeeIdAsync(TenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, EmployeeIdentityDto> { [priya] = new("Priya", avatar) });

        var result = await Handler().Handle(new SearchProjectMemberCandidatesQuery("  pri "), default);

        result.Value!.Should().ContainSingle().Which.Should().Be(new ProjectMemberCandidateResponse(priya, "Priya", avatar));
    }

    [Fact]
    public async Task Rejects_an_unauthenticated_caller()
    {
        _currentUser.Setup(x => x.IsAuthenticated).Returns(false);

        (await Handler().Handle(new SearchProjectMemberCandidatesQuery(null), default)).StatusCode.Should().Be(403);
        _directory.VerifyNoOtherCalls();
    }
}
