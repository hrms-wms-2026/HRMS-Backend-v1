namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution;

/// <summary>Applies one configuration template type to a tenant. One implementation per
/// <c>template_type</c>; types without an executor only write the audit row.
///
/// Rules every executor follows: never overwrite tenant data (anything that already exists is
/// skipped and reported as a warning), and never save outside the caller's transaction - the apply
/// handler wraps the executor and the audit row in one transaction, so a failure leaves nothing.</summary>
public interface IConfigurationTemplateExecutor
{
    string TemplateType { get; }

    /// <summary>Checks a payload with the same validators the tenant screens use. Empty = valid.</summary>
    Task<IReadOnlyList<string>> ValidatePayloadAsync(string payloadJson, CancellationToken ct = default);

    Task<ConfigurationTemplateExecutionResult> ExecuteAsync(Guid tenantId, string payloadJson, CancellationToken ct);
}

public sealed record ConfigurationTemplateExecutionResult(
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Warnings);

/// <summary>Finds the executor for a template type.</summary>
public sealed class ConfigurationTemplateExecutorResolver
{
    private readonly IReadOnlyDictionary<string, IConfigurationTemplateExecutor> _byType;

    public ConfigurationTemplateExecutorResolver(IEnumerable<IConfigurationTemplateExecutor> executors)
    {
        _byType = executors.ToDictionary(e => e.TemplateType, StringComparer.Ordinal);
    }

    public IConfigurationTemplateExecutor? For(string templateType) =>
        _byType.TryGetValue(templateType, out var executor) ? executor : null;

    /// <summary>Payload errors for a template of <paramref name="templateType"/>; empty when the type
    /// has no executor (free JSON) or the payload is valid.</summary>
    public async Task<IReadOnlyList<string>> ValidateAsync(string templateType, string payloadJson, CancellationToken ct = default) =>
        For(templateType) is { } executor ? await executor.ValidatePayloadAsync(payloadJson, ct) : [];
}

/// <summary>A template could not be applied for a reason other than "already exists". The apply is
/// rolled back and the message is returned to the platform admin.</summary>
public sealed class ConfigurationTemplateExecutionException(string message) : Exception(message);
