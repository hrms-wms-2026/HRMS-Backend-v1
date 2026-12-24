using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Infrastructure.Persistence;

/// <summary>
/// Opens the scope's ApplicationDbContext connection once. TenantRlsInterceptor keeps SESSION_CONTEXT right on
/// the open connection, and the DbContext closes it when the scope is disposed.
/// </summary>
public sealed class ScopeDbConnection(ApplicationDbContext db, ILogger<ScopeDbConnection> logger) : IScopeDbConnection
{
    public async Task KeepOpenAsync(CancellationToken ct)
    {
        try
        {
            await db.Database.OpenConnectionAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not keep the scope's database connection open; EF will open it per query.");
        }
    }
}
