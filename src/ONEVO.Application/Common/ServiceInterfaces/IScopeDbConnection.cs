namespace ONEVO.Application.Common.ServiceInterfaces;

/// <summary>
/// Keeps the current DI scope's database connection open, so EF does not open and close it around every query.
/// RequestDbConnectionMiddleware does this for the request's own scope; code that creates a scope of its own
/// and runs several queries in it asks for the same here. Set the scope's tenant context first.
/// </summary>
public interface IScopeDbConnection
{
    /// <summary>Opens the connection; it closes when the scope ends. A failed open is logged, not thrown:
    /// EF then opens per query, with its retry.</summary>
    Task KeepOpenAsync(CancellationToken ct);
}
