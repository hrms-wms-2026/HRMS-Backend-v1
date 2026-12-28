using System.Text.Json;
using System.Text.Json.Serialization;

namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.Checklists;

/// <summary>Payload of an <c>onboarding</c> configuration template, schema version 1: onboarding and
/// offboarding checklist templates. Each one is created once per active company of the tenant. Tasks
/// use the checklist builder's fields (the same camelCase shape as <c>ChecklistTemplate.TasksJson</c>),
/// except that a system template names no person or position: a task not owned by the employee is
/// assigned to the tenant owner when applied, and HR reassigns it in Checklist templates.</summary>
public sealed record ChecklistTemplatePackPayloadV1(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("checklist_templates")] IReadOnlyList<ChecklistTemplatePackItem> ChecklistTemplates)
{
    public const int CurrentSchemaVersion = 1;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
    };

    public static ChecklistTemplatePackPayloadV1 Parse(string payloadJson) =>
        JsonSerializer.Deserialize<ChecklistTemplatePackPayloadV1>(payloadJson, JsonOptions)
        ?? throw new JsonException("The payload is empty.");
}

public sealed record ChecklistTemplatePackItem(
    [property: JsonPropertyName("template_type")] string TemplateType,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("tasks")] IReadOnlyList<ChecklistTemplatePackTask> Tasks);

public sealed record ChecklistTemplatePackTask(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("ownerType")] string OwnerType,
    [property: JsonPropertyName("dueOffsetDays")] int DueOffsetDays,
    [property: JsonPropertyName("sequence")] int? Sequence,
    [property: JsonPropertyName("isRequired")] bool IsRequired,
    [property: JsonPropertyName("category")] string? Category,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("priority")] string? Priority);
