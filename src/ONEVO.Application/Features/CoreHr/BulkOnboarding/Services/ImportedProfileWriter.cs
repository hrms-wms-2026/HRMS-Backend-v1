using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;
using OnboardingDraftEntity = ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Puts the profile details an import collected onto the employee its draft becomes.</summary>
public interface IImportedProfileWriter
{
    /// <summary>Sets the employee's own fields. Safe before the employee is saved.</summary>
    void ApplyToEmployee(OnboardingDraftEntity draft, EmployeeEntity employee);

    /// <summary>Adds the address, emergency contact and bank account. The employee row must already be in the database;
    /// the caller saves.</summary>
    Task AddDetailsAsync(OnboardingDraftEntity draft, Guid employeeId, Guid actingUserId, CancellationToken ct);
}

public sealed class ImportedProfileWriter(
    BulkImportCodec codec, IEmployeeProfileRepository profiles, IEncryptionService encryption, IDateTimeProvider clock) : IImportedProfileWriter
{
    /// <summary>What the onboarding draft itself has no place for.</summary>
    public static readonly IReadOnlyList<string> Keys =
        [Fields.Phone, Fields.DateOfBirth, Fields.Gender, .. Fields.AddressKeys, .. Fields.EmergencyKeys, .. Fields.BankKeys];

    public void ApplyToEmployee(OnboardingDraftEntity draft, EmployeeEntity employee)
    {
        if (draft.ImportedProfileEncrypted is null)
            return;
        var values = Read(draft);
        employee.Phone = values.GetValueOrDefault(Fields.Phone) ?? employee.Phone;
        employee.Gender = values.GetValueOrDefault(Fields.Gender) ?? employee.Gender;
        if (DateOnly.TryParse(values.GetValueOrDefault(Fields.DateOfBirth), System.Globalization.CultureInfo.InvariantCulture, out var born))
            employee.DateOfBirth = born;
    }

    public async Task AddDetailsAsync(OnboardingDraftEntity draft, Guid employeeId, Guid actingUserId, CancellationToken ct)
    {
        if (draft.ImportedProfileEncrypted is null)
            return;
        var values = Read(draft);
        string Get(string key) => values.GetValueOrDefault(key) ?? string.Empty;
        T New<T>(T entity) where T : ONEVO.Domain.Common.BaseEntity
        {
            entity.Id = Guid.NewGuid();
            entity.TenantId = draft.TenantId;
            entity.CreatedById = actingUserId;
            entity.CreatedAt = clock.UtcNow;
            return entity;
        }

        if (BulkImportAddress.Write(k => values.GetValueOrDefault(k)) is { } address)
            await profiles.AddAddressAsync(New(new EmployeeAddress
            {
                EmployeeId = employeeId, AddressType = BulkImportAddress.PermanentType, AddressJson = address, IsPrimary = true,
            }), ct);
        if (Fields.EmergencyRequiredKeys.All(values.ContainsKey))
            await profiles.AddEmergencyContactAsync(New(new EmployeeEmergencyContact
            {
                EmployeeId = employeeId, Name = Get(Fields.EmergencyName), Relationship = Get(Fields.EmergencyRelationship),
                Phone = Get(Fields.EmergencyPhone), Email = values.GetValueOrDefault(Fields.EmergencyEmail), IsPrimary = true,
            }), ct);
        if (Fields.BankRequiredKeys.All(values.ContainsKey))
            await profiles.AddBankDetailAsync(New(new EmployeeBankDetail
            {
                EmployeeId = employeeId, BankName = Get(Fields.BankName), BranchName = Get(Fields.BankBranch),
                AccountHolderName = Get(Fields.BankAccountHolder), AccountNumberEncrypted = encryption.Encrypt(Get(Fields.BankAccountNumber)),
                AccountType = Get(Fields.BankAccountType), RoutingNumber = values.GetValueOrDefault(Fields.BankRoutingNumber), IsPrimary = true,
            }), ct);
        // Used up: bank details are not kept a second time on the finished draft.
        draft.ImportedProfileEncrypted = null;
    }

    private Dictionary<string, string> Read(OnboardingDraftEntity draft) =>
        codec.Read<Dictionary<string, string>>(draft.ImportedProfileEncrypted);
}
