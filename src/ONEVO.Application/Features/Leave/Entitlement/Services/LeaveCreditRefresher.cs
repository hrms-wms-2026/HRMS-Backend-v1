using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Application.Features.Leave.Entitlement.Services;

/// <summary>Credits leave straight after a policy or assignment change, so balances show the new
/// hours at once instead of after the nightly <c>LeaveCreditJob</c>. It does the same work as that
/// job (crediting is idempotent), so a failure here is only logged: the change itself is already
/// saved and the nightly run will credit it.</summary>
public sealed class LeaveCreditRefresher
{
    private readonly IEmployeeRepository _employees;
    private readonly ILeaveCreditService _credits;
    private readonly IDateTimeProvider _clock;
    private readonly ILogger<LeaveCreditRefresher> _logger;

    public LeaveCreditRefresher(
        IEmployeeRepository employees, ILeaveCreditService credits, IDateTimeProvider clock,
        ILogger<LeaveCreditRefresher> logger)
    {
        _employees = employees;
        _credits = credits;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Credits the given employees, or every active employee of the tenant when
    /// <paramref name="employeeIds"/> is null.</summary>
    public async Task RefreshAsync(
        Guid tenantId, IReadOnlyCollection<Guid>? employeeIds, Guid? actorId, CancellationToken ct)
    {
        try
        {
            var ids = employeeIds
                ?? (await _employees.ListActiveByLegalEntityAsync(tenantId, null, ct)).Select(e => e.Id).ToList();
            var today = _clock.Today;
            await _credits.CreditAsync(tenantId, ids, today.Year, today, false, actorId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Immediate leave crediting failed for tenant {TenantId}; the nightly leave credit job will retry.",
                tenantId);
        }
    }
}
