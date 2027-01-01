namespace ONEVO.Application.Features.Storage.File.Helpers;

public sealed record UploadPurposeRule(
    long MaxSizeBytes,
    IReadOnlyList<string> AllowedContentTypes,
    IReadOnlyList<string> AllowedExtensions);

public static class UploadPurposeCatalog
{
    public const string CompanyLogo = "company_logo";
    public const string EmployeeAvatar = "employee_avatar";
    public const string GenericDocument = "generic_document";
    public const string EmployeeDocument = "employee_document";
    public const string LeaveSupportingDocument = "leave_supporting_document";
    public const string ProjectCover = "project_cover";
    public const string ProjectBanner = "project_banner";
    public const string MonitoringFaceScan = "monitoring_face_scan";
    public const string BiometricReferencePhoto = "biometric_reference_photo";
    public const string MonitoringScreenshot = "monitoring_screenshot";
    public const string ObjectiveAsset = "objective_asset";
    public const string TaskAttachment = "task_attachment";
    public const string TaskDescriptionImage = "task_description_image";
    public const string CommentAttachment = "comment_attachment";
    public const string CommentDescriptionImage = "comment_description_image";
    public const string ConversationAttachment = "conversation_attachment";
    public const string ConversationAvatar = "conversation_avatar";
    public const string SupportTicketAttachment = "support_ticket_attachment";
    /// <summary>The original roster of a bulk onboarding import. Downloaded only through the import itself.</summary>
    public const string BulkOnboardingSource = "bulk_onboarding_source";

    private static readonly IReadOnlyList<string> ImageContentTypes = new[]
    {
        "image/png", "image/jpeg", "image/webp"
    };

    private static readonly IReadOnlyList<string> ImageExtensions = new[]
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };

    private static readonly IReadOnlyList<string> ObjectiveAssetContentTypes = new[]
    {
        "application/pdf", "image/png", "image/jpeg", "image/gif",
        "application/msword",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.ms-excel",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "application/zip", "application/x-zip-compressed",
        // Accepted as a fallback the browser reports for .zip/.xls/.xlsx specifically
        // (see ContentTypeMatchesExtension) — not a blanket allowance, since that
        // second check still restricts which extensions may use it.
        "application/octet-stream"
    };

    private static readonly IReadOnlyList<string> ObjectiveAssetExtensions = new[]
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".doc", ".docx", ".xls", ".xlsx", ".zip"
    };

    private static readonly IReadOnlyList<string> TaskAttachmentContentTypes = new[]
    {
        "application/pdf", "image/png", "image/jpeg", "image/webp", "image/gif",
        "application/msword",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.ms-excel",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "application/zip", "application/x-zip-compressed", "application/octet-stream"
    };

    private static readonly IReadOnlyList<string> TaskAttachmentExtensions = new[]
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".doc", ".docx", ".xls", ".xlsx", ".zip"
    };

    // Chat files: everything a task attachment allows, plus common video and audio formats.
    private static readonly IReadOnlyList<string> ConversationAttachmentContentTypes = TaskAttachmentContentTypes
        .Concat(new[] { "video/mp4", "video/webm", "video/quicktime", "video/ogg", "audio/mpeg", "audio/mp3", "audio/wav", "audio/x-wav", "audio/wave", "audio/mp4", "audio/x-m4a", "audio/ogg", "audio/webm" })
        .ToList();

    private static readonly IReadOnlyList<string> ConversationAttachmentExtensions = TaskAttachmentExtensions
        .Concat(new[] { ".mp4", ".webm", ".mov", ".mp3", ".wav", ".m4a", ".ogg" })
        .ToList();

    private static readonly Dictionary<string, UploadPurposeRule> Rules = new()
    {
        [CompanyLogo] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [EmployeeAvatar] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [MonitoringFaceScan] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [BiometricReferencePhoto] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [MonitoringScreenshot] = new UploadPurposeRule(10 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [ProjectCover] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [ProjectBanner] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [BulkOnboardingSource] = new UploadPurposeRule(
            5 * 1024 * 1024,
            new[] { "text/csv", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
            new[] { ".csv", ".xlsx" }),
        [GenericDocument] = new UploadPurposeRule(
            25 * 1024 * 1024,
            new[]
            {
                "application/pdf", "image/png", "image/jpeg",
                "application/msword",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            },
            new[] { ".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx" }),
        [EmployeeDocument] = new UploadPurposeRule(
            10 * 1024 * 1024,
            new[]
            {
                "application/pdf", "image/png", "image/jpeg",
                "application/msword",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            },
            new[] { ".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx" }),
        [LeaveSupportingDocument] = new UploadPurposeRule(
            25 * 1024 * 1024,
            new[]
            {
                "application/pdf", "image/png", "image/jpeg",
                "application/msword",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            },
            new[] { ".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx" }),
        [ObjectiveAsset] = new UploadPurposeRule(25 * 1024 * 1024, ObjectiveAssetContentTypes, ObjectiveAssetExtensions),
        [TaskAttachment] = new UploadPurposeRule(25 * 1024 * 1024, TaskAttachmentContentTypes, TaskAttachmentExtensions),
        [TaskDescriptionImage] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [CommentAttachment] = new UploadPurposeRule(25 * 1024 * 1024, TaskAttachmentContentTypes, TaskAttachmentExtensions),
        [CommentDescriptionImage] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [ConversationAttachment] = new UploadPurposeRule(25 * 1024 * 1024, ConversationAttachmentContentTypes, ConversationAttachmentExtensions),
        [ConversationAvatar] = new UploadPurposeRule(5 * 1024 * 1024, ImageContentTypes, ImageExtensions),
        [SupportTicketAttachment] = new UploadPurposeRule(25 * 1024 * 1024, TaskAttachmentContentTypes, TaskAttachmentExtensions)
    };

    public static IReadOnlyList<string> SupportedPurposes => Rules.Keys.ToList();

    public static bool IsSupported(string purpose)
    {
        return Rules.ContainsKey(purpose);
    }

    public static UploadPurposeRule? GetRule(string purpose)
    {
        return Rules.TryGetValue(purpose, out var rule) ? rule : null;
    }
}
