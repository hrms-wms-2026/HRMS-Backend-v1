namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

public static class BulkImportFieldTypes
{
    public const string Text = "text";
    public const string Email = "email";
    public const string Phone = "phone";
    public const string Date = "date";
    public const string Option = "option";
    public const string Identifier = "identifier";
    public const string Department = "department";
    public const string Position = "position";
    public const string WorkMode = "work_mode";
    public const string Manager = "manager";
    public const string Checklist = "checklist";
}

/// <param name="ExistingLockReason">Why the field of an employee who already exists cannot be changed by an import;
/// null when it can.</param>
public sealed record BulkImportField(
    string Key, string Label, string Category, string DataType, bool Required, bool Sensitive, int MaxLength,
    string Example, string? ExistingLockReason, IReadOnlyList<string> Aliases);

/// <summary>Every employee field a roster column can be mapped to. A field is listed only when the product already has
/// a place to store it and a rule that checks it. Adding one here makes it mappable, checked, editable, comparable and
/// exportable; nothing else keeps its own list.</summary>
public static class BulkImportFieldCatalog
{
    public const string Contact = "Contact information";
    public const string Personal = "Personal information";
    public const string Employment = "Employment and organization";
    public const string Bank = "Bank details";

    public const string FirstName = "firstName";
    public const string LastName = "lastName";
    public const string WorkEmail = "workEmail";
    public const string EmployeeNumber = "employeeNumber";
    public const string StartDate = "startDate";
    public const string EmploymentType = "employmentType";
    public const string WorkMode = "workMode";
    public const string Department = "department";
    public const string Position = "position";
    public const string ReportingManager = "reportingManager";
    public const string ChecklistTemplate = "checklistTemplate";
    public const string Phone = "phone";
    public const string DateOfBirth = "dateOfBirth";
    public const string Gender = "gender";
    public const string AddressLine1 = "addressLine1";
    public const string AddressLine2 = "addressLine2";
    public const string AddressCity = "addressCity";
    public const string AddressState = "addressState";
    public const string AddressPostalCode = "addressPostalCode";
    public const string AddressCountry = "addressCountry";
    public const string EmergencyName = "emergencyContactName";
    public const string EmergencyRelationship = "emergencyContactRelationship";
    public const string EmergencyPhone = "emergencyContactPhone";
    public const string EmergencyEmail = "emergencyContactEmail";
    public const string BankName = "bankName";
    public const string BankBranch = "bankBranch";
    public const string BankAccountHolder = "bankAccountHolder";
    public const string BankAccountNumber = "bankAccountNumber";
    public const string BankAccountType = "bankAccountType";
    public const string BankRoutingNumber = "bankRoutingNumber";

    public static readonly IReadOnlyList<string> AddressKeys =
        [AddressLine1, AddressLine2, AddressCity, AddressState, AddressPostalCode, AddressCountry];
    public static readonly IReadOnlyList<string> EmergencyKeys =
        [EmergencyName, EmergencyRelationship, EmergencyPhone, EmergencyEmail];
    /// <summary>All of a group's required parts must be present before any of it can be saved.</summary>
    public static readonly IReadOnlyList<string> EmergencyRequiredKeys = [EmergencyName, EmergencyRelationship, EmergencyPhone];
    public static readonly IReadOnlyList<string> BankKeys =
        [BankName, BankBranch, BankAccountHolder, BankAccountNumber, BankAccountType, BankRoutingNumber];
    public static readonly IReadOnlyList<string> BankRequiredKeys =
        [BankName, BankBranch, BankAccountHolder, BankAccountNumber, BankAccountType];

    private const string EmailLock = "A work email is the person's sign-in. Change it in their profile, not from a file.";
    private const string StartDateLock = "The start date of an existing employee cannot be changed by an import.";
    private const string ChecklistLock = "A checklist is only used when someone is onboarded.";

    public static readonly IReadOnlyList<BulkImportField> All =
    [
        F(FirstName, "First name", Personal, BulkImportFieldTypes.Text, 100, "Jane", required: true, aliases: ["first", "given name", "forename"]),
        F(LastName, "Last name", Personal, BulkImportFieldTypes.Text, 100, "Doe", required: true, aliases: ["last", "surname", "family name"]),
        F(WorkEmail, "Work email", Contact, BulkImportFieldTypes.Email, 255, "jane.doe@example.com", required: true, locked: EmailLock,
            aliases: ["email", "email address", "e mail", "mail", "company email", "official email"]),
        F(EmployeeNumber, "Employee number", Employment, BulkImportFieldTypes.Identifier, 20, "EMP-0101", required: true,
            aliases: ["employee no", "employee id", "emp id", "emp no", "staff id", "staff no", "staff number"]),
        F(StartDate, "Start date", Employment, BulkImportFieldTypes.Date, 10, "2026-09-01", required: true, locked: StartDateLock,
            aliases: ["joining date", "date of joining", "hire date", "join date", "date joined"]),
        F(EmploymentType, "Employment type", Employment, BulkImportFieldTypes.Option, 30, "Full-time", required: true,
            aliases: ["employment", "contract type", "employee type"]),
        F(WorkMode, "Work mode", Employment, BulkImportFieldTypes.WorkMode, 100, "", required: true, aliases: ["working mode", "work type"]),
        F(Department, "Department", Employment, BulkImportFieldTypes.Department, 100, "", aliases: ["dept", "department name"]),
        F(Position, "Position", Employment, BulkImportFieldTypes.Position, 100, "", aliases: ["job title", "title", "role", "designation", "position name"]),
        F(ReportingManager, "Reporting manager", Employment, BulkImportFieldTypes.Manager, 255, "",
            aliases: ["manager", "reports to", "team lead", "manager email", "reporting manager email", "supervisor", "line manager"]),
        F(ChecklistTemplate, "Onboarding checklist", Employment, BulkImportFieldTypes.Checklist, 200, "", locked: ChecklistLock,
            aliases: ["checklist template", "template", "checklist"]),
        F(Phone, "Phone number", Contact, BulkImportFieldTypes.Phone, 20, "+94771234567",
            aliases: ["phone", "mobile", "mobile number", "contact number", "telephone", "contact no", "phone no", "mobile no"]),
        F(AddressLine1, "Address line 1", Contact, BulkImportFieldTypes.Text, 200, "", aliases: ["address", "street", "street address", "home address"]),
        F(AddressLine2, "Address line 2", Contact, BulkImportFieldTypes.Text, 200, ""),
        F(AddressCity, "City", Contact, BulkImportFieldTypes.Text, 100, "", aliases: ["town"]),
        F(AddressState, "State or province", Contact, BulkImportFieldTypes.Text, 100, "", aliases: ["state", "province", "region"]),
        F(AddressPostalCode, "Postal code", Contact, BulkImportFieldTypes.Text, 20, "", aliases: ["zip", "zip code", "postcode"]),
        F(AddressCountry, "Country", Contact, BulkImportFieldTypes.Text, 100, ""),
        F(EmergencyName, "Emergency contact name", Contact, BulkImportFieldTypes.Text, 100, "", aliases: ["emergency contact"]),
        F(EmergencyRelationship, "Emergency contact relationship", Contact, BulkImportFieldTypes.Text, 30, ""),
        F(EmergencyPhone, "Emergency contact phone", Contact, BulkImportFieldTypes.Phone, 20, "", aliases: ["emergency phone", "emergency contact number"]),
        F(EmergencyEmail, "Emergency contact email", Contact, BulkImportFieldTypes.Email, 255, ""),
        F(DateOfBirth, "Date of birth", Personal, BulkImportFieldTypes.Date, 10, "", aliases: ["dob", "birth date", "birthday"]),
        F(Gender, "Gender", Personal, BulkImportFieldTypes.Option, 10, "", aliases: ["sex"]),
        F(BankName, "Bank name", Bank, BulkImportFieldTypes.Text, 100, "", sensitive: true, aliases: ["bank"]),
        F(BankBranch, "Bank branch", Bank, BulkImportFieldTypes.Text, 100, "", sensitive: true, aliases: ["branch", "branch name"]),
        F(BankAccountHolder, "Account holder name", Bank, BulkImportFieldTypes.Text, 100, "", sensitive: true, aliases: ["account name", "account holder"]),
        F(BankAccountNumber, "Bank account number", Bank, BulkImportFieldTypes.Text, 34, "", sensitive: true, aliases: ["account number", "account no", "iban"]),
        F(BankAccountType, "Bank account type", Bank, BulkImportFieldTypes.Text, 30, "", sensitive: true, aliases: ["account type"]),
        F(BankRoutingNumber, "Bank routing number", Bank, BulkImportFieldTypes.Text, 20, "", sensitive: true, aliases: ["routing number", "swift", "swift code", "sort code"]),
    ];

    private static readonly Dictionary<string, BulkImportField> ByKey = All.ToDictionary(f => f.Key, StringComparer.Ordinal);

    public static BulkImportField? Find(string? key) => key is null ? null : ByKey.GetValueOrDefault(key);

    public static BulkImportField Get(string key) => ByKey[key];

    /// <summary>The fields this person may map, see and edit. Bank details need the sensitive-data permission.</summary>
    public static IReadOnlyList<BulkImportField> Allowed(bool canReadSensitive) =>
        canReadSensitive ? All : All.Where(f => !f.Sensitive).ToList();

    private static BulkImportField F(
        string key, string label, string category, string type, int maxLength, string example, bool required = false,
        bool sensitive = false, string? locked = null, string[]? aliases = null) =>
        new(key, label, category, type, required, sensitive, maxLength, example, locked, aliases ?? []);
}
