using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Leave.Informing;

namespace ONEVO.Application.Features.Leave.Covering;

/// <summary>The chat of a cover request: the person who is away and the person asked, nobody else.</summary>
public sealed class TaskCoverConversationSubjectResolver(ITaskCoverRepository covers, IEmployeeRepository employees) : IConversationSubjectResolver
{
    public string Source => TaskCoverInboxKinds.Source;

    public async Task<ConversationSubject?> ResolveAsync(Guid tenantId, ItemRef subject, CancellationToken ct)
    {
        if (subject.Kind != TaskCoverInboxKinds.Cover || await covers.GetAsync(tenantId, subject.Id, ct) is not { } row)
            return null;
        var away = (await employees.ListByIdsAsync(tenantId, [row.Request.EmployeeId], ct)).GetValueOrDefault(row.Request.EmployeeId);
        return new ConversationSubject(
            [row.Request.EmployeeId, row.Cover.CoverEmployeeId],
            $"Task cover - {(away is null ? "Employee" : TimeOffInformNotifier.Name(away))}", null, EvidenceAt: row.Cover.CreatedAt);
    }
}
