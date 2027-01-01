using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Reads and writes the encrypted parts of a staged row.</summary>
public sealed class BulkImportCodec(IEncryptionService encryption)
{
    public string[] Cells(BulkOnboardingRevisionRow row) => Read<List<string>>(row.CellsEncrypted).ToArray();
    public Dictionary<string, BulkImportFieldEdit> Edits(BulkOnboardingRevisionRow row) =>
        Read<Dictionary<string, BulkImportFieldEdit>>(row.EditsEncrypted);
    public Dictionary<string, BulkImportFieldValue> Values(BulkOnboardingRevisionRow row) =>
        Read<Dictionary<string, BulkImportFieldValue>>(row.ValuesEncrypted);
    public List<BulkImportDifference> Differences(BulkOnboardingRevisionRow row) =>
        Read<List<BulkImportDifference>>(row.DifferencesEncrypted);
    public static List<BulkImportIssue> Issues(BulkOnboardingRevisionRow row) => BulkImportJson.Read<List<BulkImportIssue>>(row.IssuesJson);

    public string Write<T>(T value) => encryption.Encrypt(BulkImportJson.Write(value));

    public T Read<T>(string? encrypted) where T : new() =>
        string.IsNullOrEmpty(encrypted) ? new T() : BulkImportJson.Read<T>(encryption.Decrypt(encrypted));
}
