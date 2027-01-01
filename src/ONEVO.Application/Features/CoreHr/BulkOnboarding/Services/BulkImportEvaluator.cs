using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.OnboardingDraft.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;
using Codes = ONEVO.Application.Features.CoreHr.BulkOnboarding.Models.BulkImportIssueCodes;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>One person of the run going through an evaluation: the staged input, then everything found out about it.</summary>
public sealed class BulkImportCandidate
{
    public required BulkOnboardingBatchRow Record { get; init; }
    public required BulkOnboardingRevisionRow Row { get; init; }
    public required IReadOnlyList<string> Cells { get; init; }
    public required IReadOnlyList<BulkImportColumnMapping> Mapping { get; init; }
    public required BulkImportOptions Options { get; init; }
    public required Dictionary<string, BulkImportFieldEdit> Edits { get; init; }
    /// <summary>Already being onboarded or waiting for an approval: its data is fixed and only read by others.</summary>
    public bool Locked { get; init; }

    public Dictionary<string, BulkImportFieldValue> Values { get; } = new(StringComparer.Ordinal);
    public List<BulkImportIssue> Issues { get; } = [];
    public List<BulkImportDifference> Differences { get; } = [];
    public BulkImportEmployee? Existing { get; set; }

    public bool Blocked => Issues.Any(i => i.Blocking);
    public string? Value(string key) => Values.GetValueOrDefault(key)?.Value;
    public string Name => $"{Values.GetValueOrDefault(Fields.FirstName)?.Display} {Values.GetValueOrDefault(Fields.LastName)?.Display}".Trim();
}

/// <summary>Checks staged people against the company as it is now plus the changes staged in the same import. Pure: it
/// reads nothing and saves nothing, and finds every problem of a row rather than the first one.</summary>
public static partial class BulkImportEvaluator
{
    private static readonly string[] Genders = ["male", "female", "other"];

    public static void Evaluate(
        IReadOnlyList<BulkImportCandidate> candidates, BulkImportReferenceData data, bool detectDifferences = true)
    {
        var lookup = new Lookup(data, candidates);
        var open = candidates.Where(c => !c.Locked).ToList();

        foreach (var candidate in candidates)
            ReadValues(candidate, lookup);
        foreach (var candidate in open)
            MatchEmployee(candidate, lookup);
        MarkDuplicates(candidates);
        foreach (var candidate in candidates)
            ReadManager(candidate, lookup);

        var newPeople = open.Where(c => c.Existing is null).ToList();
        foreach (var candidate in newPeople)
            CheckNewPerson(candidate, lookup);
        MarkManagerLoops(newPeople, lookup);
        HoldPeopleWithoutTheirManager(newPeople, lookup);
        AllocatePlaces(newPeople, lookup);
        HoldPeopleWithoutTheirManager(newPeople, lookup);

        foreach (var candidate in open.Where(c => c.Existing is not null))
        {
            if (detectDifferences)
                Compare(candidate, lookup);
            // Nothing in the file can make an existing employee "not onboardable": a value that cannot be used is
            // listed as a difference that cannot be applied, and only a mix-up of identities still blocks.
            candidate.Issues.RemoveAll(i => i.Code is not (Codes.IdentityConflict or Codes.DuplicateFileIdentity or Codes.LinkReview));
        }
    }

    public static string Hash(string fieldKey, string? value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fieldKey}\n{value}"))).ToLowerInvariant();

    /// <summary>A masked cell from one of our own downloads ("••••1234") says nothing about the real value.</summary>
    public static bool IsMasked(string text) => text.Contains('•') || (text.Length >= 3 && text.All(c => c is '*' or ' '));

    // ---- Values -----------------------------------------------------------------------------------------------

    private static void ReadValues(BulkImportCandidate c, Lookup lookup)
    {
        foreach (var column in c.Mapping)
        {
            if (column.FieldKey is null || Fields.Find(column.FieldKey) is not { } field || column.Index >= c.Cells.Count)
                continue;
            var text = c.Cells[column.Index].Trim();
            if (text.Length > 0 && !IsMasked(text) && !c.Edits.ContainsKey(field.Key))
                c.Values[field.Key] = Read(c, field, text, BulkImportValueSource.File, lookup);
        }

        foreach (var (key, edit) in c.Edits)
        {
            if (Fields.Find(key) is { } field && !string.IsNullOrWhiteSpace(edit.Value))
                c.Values[key] = Read(c, field, edit.Value.Trim(), BulkImportValueSource.Edit, lookup);
        }

        CheckPosition(c, lookup);
    }

    private static BulkImportFieldValue Read(
        BulkImportCandidate c, BulkImportField field, string text, string source, Lookup lookup)
    {
        BulkImportFieldValue Ok(string value, string? display = null) => new(text, value, display ?? value, source);
        BulkImportFieldValue Bad(string code, string message, string? suggestion = null)
        {
            c.Issues.Add(new BulkImportIssue(code, field.Key, message, RelatedId: suggestion));
            return new BulkImportFieldValue(text, null, field.Sensitive ? null : text, source);
        }

        if (text.Length > field.MaxLength && field.DataType is not (BulkImportFieldTypes.Department
            or BulkImportFieldTypes.Position or BulkImportFieldTypes.Manager or BulkImportFieldTypes.Date))
            return Bad(
                field.Key == Fields.EmployeeNumber ? Codes.EmployeeNumberInvalid : Codes.FieldTypeInvalid,
                $"{field.Label} can have at most {field.MaxLength} characters.");

        switch (field.DataType)
        {
            case BulkImportFieldTypes.Email:
                return EmailPattern().IsMatch(text)
                    ? Ok(text)
                    : Bad(Codes.EmailInvalid, $"\"{text}\" is not a valid email address.");

            case BulkImportFieldTypes.Phone:
                var phone = NormalizePhone(text);
                return PhonePattern().IsMatch(phone)
                    ? Ok(phone)
                    : Bad(Codes.FieldTypeInvalid, "Enter the phone number with its country code, for example +94771234567.");

            case BulkImportFieldTypes.Identifier:
                return EmployeeNumberRules.IsValidFormat(text)
                    ? Ok(text)
                    : Bad(Codes.EmployeeNumberInvalid, EmployeeNumberRules.InvalidFormatMessage);

            case BulkImportFieldTypes.Date:
                var format = c.Options.DateFormats.GetValueOrDefault(field.Key) ?? lookup.DetectedDateFormat(c, field.Key);
                var date = BulkImportDates.Parse(text, format, out var ambiguous);
                if (ambiguous)
                    return Bad(Codes.DateAmbiguous,
                        $"\"{text}\" could be read as two different dates. Choose the date format in Import options, or enter the date here.");
                if (date is null)
                    return Bad(Codes.DateInvalid, $"\"{text}\" is not a date we can read. Use YYYY-MM-DD, for example 2026-09-01.");
                if (field.Key == Fields.DateOfBirth && date > DateOnly.FromDateTime(DateTime.UtcNow))
                    return Bad(Codes.DateInvalid, "The date of birth cannot be in the future.");
                return Ok(BulkImportDates.Format(date.Value));

            case BulkImportFieldTypes.Option when field.Key == Fields.Gender:
                var gender = text.ToLowerInvariant() switch { "m" => "male", "f" => "female", var other => other };
                return Genders.Contains(gender)
                    ? Ok(gender, char.ToUpperInvariant(gender[0]) + gender[1..])
                    : Bad(Codes.OptionNotFound, $"\"{text}\" is not a known gender. Use Male, Female or Other.");

            case BulkImportFieldTypes.Option:
                var type = lookup.FindEmploymentType(text);
                return type is null
                    ? Bad(Codes.OptionNotFound, $"\"{text}\" is not a known employment type.")
                    : Ok(type.Value, type.Name);

            case BulkImportFieldTypes.WorkMode:
                var mode = lookup.FindWorkMode(text);
                return mode is null
                    ? Bad(Codes.OptionNotFound, $"\"{text}\" is not a work mode of this company.")
                    : Ok(mode.Value, mode.Name);

            case BulkImportFieldTypes.Department:
                var department = lookup.FindDepartment(text);
                return department is null
                    ? Bad(Codes.DepartmentNotFound, $"The department \"{text}\" does not exist in this company.",
                        lookup.SuggestDepartment(text))
                    : Ok(department.Ref, department.Name);

            // Which position or checklist a name means depends on the department, and a manager may be another row, so
            // these are settled once every row has been read.
            case BulkImportFieldTypes.Position or BulkImportFieldTypes.Manager or BulkImportFieldTypes.Checklist:
                return new BulkImportFieldValue(text, null, text, source);

            default:
                return Ok(text);
        }
    }

    private static void CheckPosition(BulkImportCandidate c, Lookup lookup)
    {
        if (c.Values.GetValueOrDefault(Fields.Position) is not { } value)
            return;
        var departmentRef = c.Value(Fields.Department);
        var position = lookup.FindPosition(value.Raw!, departmentRef);
        if (position is null)
        {
            var elsewhere = departmentRef is null ? null : lookup.FindPosition(value.Raw!, null);
            c.Issues.Add(elsewhere is null
                ? new BulkImportIssue(Codes.PositionNotFound, Fields.Position,
                    $"The position \"{value.Raw}\" does not exist in this company.",
                    RelatedId: lookup.SuggestPosition(value.Raw!, departmentRef))
                : new BulkImportIssue(Codes.PositionDepartmentMismatch, Fields.Position,
                    $"\"{elsewhere.Name}\" is not a position in {c.Values[Fields.Department].Display}.", RelatedId: elsewhere.Ref));
            return;
        }

        c.Values[Fields.Position] = value with { Value = position.Ref, Display = position.Name };
        if (!c.Values.ContainsKey(Fields.Department) && lookup.Department(position.DepartmentRef) is { } department)
            c.Values[Fields.Department] = new BulkImportFieldValue(null, department.Ref, department.Name, BulkImportValueSource.Derived);
    }

    private static void ReadManager(BulkImportCandidate c, Lookup lookup)
    {
        if (c.Values.GetValueOrDefault(Fields.ReportingManager) is not { Raw: { } text } value)
            return;

        var (reference, name, left) = lookup.FindPerson(text);
        if (reference is null)
        {
            c.Issues.Add(new BulkImportIssue(Codes.ManagerNotFound, Fields.ReportingManager,
                $"No employee and no one in this import matches \"{text}\". Use the manager's work email or employee number."));
            return;
        }
        c.Values[Fields.ReportingManager] = value with { Value = reference, Display = name };
        if (left)
            c.Issues.Add(new BulkImportIssue(Codes.ManagerUnavailable, Fields.ReportingManager,
                $"{name} no longer works here, so nobody can report to them."));
        else if (reference == BulkImportRef.Record(c.Record.Id) || reference == c.Existing?.Id.ToString())
            c.Issues.Add(new BulkImportIssue(Codes.ManagerSelf, Fields.ReportingManager,
                "An employee cannot be their own reporting manager."));
    }

    // ---- Identity --------------------------------------------------------------------------------------------

    private static void MatchEmployee(BulkImportCandidate c, Lookup lookup)
    {
        // A person this import already created or updated stays that person, whatever a later file calls them.
        if ((c.Record.OnboardedAt ?? c.Record.EmployeeUpdatedAt) is not null && c.Record.EmployeeId is { } linkedId && lookup.Employee(linkedId) is { } linked)
        {
            c.Existing = linked;
            return;
        }

        var email = c.Value(Fields.WorkEmail);
        var number = c.Value(Fields.EmployeeNumber);
        var byEmail = email is null ? null : lookup.EmployeeByEmail(email);
        var byNumber = number is null ? null : lookup.EmployeeByNumber(number);

        if (byEmail is not null && byNumber is not null && byEmail.Id != byNumber.Id)
        {
            c.Issues.Add(new BulkImportIssue(Codes.IdentityConflict, Fields.EmployeeNumber,
                $"The work email belongs to {byEmail.FullName}, but the employee number belongs to {byNumber.FullName}."));
            return;
        }
        if (byEmail is not null)
        {
            c.Existing = byEmail;
            return;
        }
        if (byNumber is null)
            return;

        // The number alone is weak evidence: it is the same person only when the name agrees and the file does not
        // give a different email. Anything else is a number typed for the wrong person.
        if (byNumber.LegalEntityId == lookup.Data.LegalEntityId && email is null && SameName(c, byNumber))
            c.Existing = byNumber;
        else
            c.Issues.Add(new BulkImportIssue(Codes.IdentityConflict, Fields.EmployeeNumber,
                $"Employee number {number} already belongs to {byNumber.FullName}. Give this person a different number."));
    }

    private static bool SameName(BulkImportCandidate c, BulkImportEmployee employee) =>
        string.Equals(c.Name, employee.FullName, StringComparison.OrdinalIgnoreCase);

    private static void MarkDuplicates(IReadOnlyList<BulkImportCandidate> candidates)
    {
        foreach (var (key, label) in new[] { (Fields.WorkEmail, "work email"), (Fields.EmployeeNumber, "employee number") })
        {
            var first = new Dictionary<string, BulkImportCandidate>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates)
            {
                if (c.Value(key) is not { } value || first.TryAdd(value, c) || c.Locked)
                    continue;
                c.Issues.Add(new BulkImportIssue(Codes.DuplicateFileIdentity, key,
                    $"The same {label} is used by {first[value].Name} (row {first[value].Record.RowNumber}).",
                    RelatedId: first[value].Record.Id.ToString()));
            }
        }

        foreach (var group in candidates.Where(c => c.Existing is not null).GroupBy(c => c.Existing!.Id).Where(g => g.Count() > 1))
            foreach (var c in group.Skip(1).Where(c => c.Issues.All(i => i.Code != Codes.DuplicateFileIdentity)))
                c.Issues.Add(new BulkImportIssue(Codes.IdentityConflict, Fields.WorkEmail,
                    $"Row {group.First().Record.RowNumber} is the same employee, {group.First().Existing!.FullName}."));
    }

    // ---- New people ------------------------------------------------------------------------------------------

    private static void CheckNewPerson(BulkImportCandidate c, Lookup lookup)
    {
        ApplyDefaults(c, lookup);
        foreach (var field in Fields.All.Where(f => f.Required && !c.Values.ContainsKey(f.Key)))
            c.Issues.Add(new BulkImportIssue(Codes.RequiredValueMissing, field.Key, $"{field.Label} is missing."));

        CheckGroup(c, Fields.EmergencyKeys, Fields.EmergencyRequiredKeys, "emergency contact");
        CheckGroup(c, Fields.BankKeys, Fields.BankRequiredKeys, "bank account");
        CheckChecklist(c, lookup);

        if (c.Value(Fields.WorkEmail) is { } email && lookup.Data.OtherDraftEmails.Contains(email.ToLowerInvariant()))
            c.Issues.Add(new BulkImportIssue(Codes.DraftConflict, Fields.WorkEmail,
                "Someone already started onboarding this person. Finish or cancel that draft first."));

        if (lookup.Position(c.Value(Fields.Position)) is not { } position)
            return;
        if (position.RequiresApproval)
            c.Issues.Add(new BulkImportIssue(Codes.PositionApprovalRequired, Fields.Position,
                $"{position.Name} gives access that needs approval. The person joins once it is approved.", Blocking: false));
        if (!c.Values.ContainsKey(Fields.ReportingManager) && position.ReportsToPositionId is { } managerPositionId)
            InferManager(c, managerPositionId, lookup);
    }

    private static void ApplyDefaults(BulkImportCandidate c, Lookup lookup)
    {
        void Default(string key, BulkImportChoice? choice)
        {
            if (choice is not null && !c.Values.ContainsKey(key))
                c.Values[key] = new BulkImportFieldValue(null, choice.Value, choice.Name, BulkImportValueSource.Default);
        }

        Default(Fields.EmploymentType, lookup.FindEmploymentType(c.Options.DefaultEmploymentType));
        Default(Fields.WorkMode, lookup.FindWorkMode(c.Options.DefaultWorkModeId?.ToString()));
        if (c.Options.DefaultChecklistTemplateId is { } checklistId
            && lookup.Data.Checklists.FirstOrDefault(t => t.Id == checklistId) is { } checklist
            && lookup.ChecklistApplies(checklist, c))
            Default(Fields.ChecklistTemplate, new BulkImportChoice(checklist.Id.ToString(), checklist.Name));
    }

    private static void CheckGroup(
        BulkImportCandidate c, IReadOnlyList<string> keys, IReadOnlyList<string> required, string label)
    {
        if (!keys.Any(c.Values.ContainsKey))
            return;
        foreach (var key in required.Where(k => !c.Values.ContainsKey(k)))
            c.Issues.Add(new BulkImportIssue(Codes.RequiredValueMissing, key,
                $"{Fields.Get(key).Label} is missing. The {label} needs it before it can be saved."));
    }

    private static void CheckChecklist(BulkImportCandidate c, Lookup lookup)
    {
        if (c.Values.GetValueOrDefault(Fields.ChecklistTemplate) is not { Raw: { } text } value)
            return;
        var named = lookup.Data.Checklists.Where(t => Same(t.Name, text) || t.Id.ToString() == text).ToList();
        if (named.FirstOrDefault(t => lookup.ChecklistApplies(t, c)) is { } match)
            c.Values[Fields.ChecklistTemplate] = value with { Value = match.Id.ToString(), Display = match.Name };
        else
            c.Issues.Add(new BulkImportIssue(Codes.ChecklistNotApplicable, Fields.ChecklistTemplate, named.Count == 0
                ? $"The onboarding checklist \"{text}\" does not exist in this company."
                : $"The onboarding checklist \"{named[0].Name}\" is not for this person's department or position."));
    }

    private static void InferManager(BulkImportCandidate c, Guid managerPositionId, Lookup lookup)
    {
        var holders = lookup.ActiveHolders(managerPositionId);
        if (holders.Count > 1)
        {
            c.Issues.Add(new BulkImportIssue(Codes.ManagerRequired, Fields.ReportingManager,
                $"{holders.Count} people hold the position this one reports to. Choose which of them is the reporting manager.",
                RelatedId: managerPositionId.ToString()));
            return;
        }
        if (holders.Count == 1)
        {
            c.Values[Fields.ReportingManager] = new BulkImportFieldValue(
                null, holders[0].Id.ToString(), holders[0].FullName, BulkImportValueSource.Derived);
            return;
        }
        var staged = lookup.Candidates
            .Where(x => x.Existing is null && x.Record.Id != c.Record.Id && x.Value(Fields.Position) == managerPositionId.ToString())
            .ToList();
        if (staged.Count == 1)
            c.Values[Fields.ReportingManager] = new BulkImportFieldValue(
                null, BulkImportRef.Record(staged[0].Record.Id), staged[0].Name, BulkImportValueSource.Derived);
    }

    private static void MarkManagerLoops(IReadOnlyList<BulkImportCandidate> people, Lookup lookup)
    {
        foreach (var start in people)
        {
            var seen = new HashSet<Guid> { start.Record.Id };
            var current = start;
            while (lookup.ManagerInRun(current) is { } manager)
            {
                if (manager.Record.Id == start.Record.Id)
                {
                    if (current.Record.Id != start.Record.Id)
                        start.Issues.Add(new BulkImportIssue(Codes.ManagerCycle, Fields.ReportingManager,
                            "The reporting managers in this import form a loop that leads back to this person."));
                    break;
                }
                if (!seen.Add(manager.Record.Id))
                    break;
                current = manager;
            }
        }
    }

    /// <summary>Nobody is onboarded without the manager the file names: while the manager is held, so are they.</summary>
    private static void HoldPeopleWithoutTheirManager(IReadOnlyList<BulkImportCandidate> people, Lookup lookup)
    {
        bool changed;
        do
        {
            changed = false;
            foreach (var c in people.Where(p => !p.Blocked))
            {
                if (c.Values.GetValueOrDefault(Fields.ReportingManager)?.Source == BulkImportValueSource.Derived
                    || lookup.ManagerInRun(c) is not { } manager || !(manager.Blocked || manager.Locked))
                    continue;
                c.Issues.Add(new BulkImportIssue(Codes.ManagerUnavailable, Fields.ReportingManager, manager.Locked
                    ? $"The reporting manager, {manager.Name}, has not been onboarded yet."
                    : $"The reporting manager, {manager.Name}, has unresolved details in this import. Resolve them or choose another manager.",
                    RelatedId: manager.Record.Id.ToString()));
                changed = true;
            }
        } while (changed);
    }

    /// <summary>Free places go to the earliest rows. Five people for three places leaves two to sort out, not five.</summary>
    private static void AllocatePlaces(IReadOnlyList<BulkImportCandidate> people, Lookup lookup)
    {
        var byPosition = people.Where(c => !c.Blocked && c.Value(Fields.Position) is not null)
            .GroupBy(c => c.Value(Fields.Position)!);
        foreach (var group in byPosition)
        {
            var position = lookup.Position(group.Key)!;
            var wanted = group.Count();
            foreach (var c in group.OrderBy(c => c.Record.RowNumber).Skip(position.Available))
                c.Issues.Add(new BulkImportIssue(Codes.PositionCapacity, Fields.Position,
                    $"{position.Name} has {position.Available} free {(position.Available == 1 ? "place" : "places")} and {wanted} {(wanted == 1 ? "person" : "people")} in this import {(wanted == 1 ? "needs" : "need")} one.",
                    RelatedId: position.Ref));
        }
    }

    // ---- Existing employees ----------------------------------------------------------------------------------

    private static void Compare(BulkImportCandidate c, Lookup lookup)
    {
        var employee = c.Existing!;
        foreach (var field in Fields.All)
        {
            if (field.Key == Fields.ChecklistTemplate || c.Values.GetValueOrDefault(field.Key) is not { } proposed
                || proposed.Source is BulkImportValueSource.Default or BulkImportValueSource.Derived)
                continue;

            var (current, currentDisplay) = lookup.CurrentValue(employee, field.Key);
            if (proposed.Value is null)
            {
                // A name that no longer exists here still equals the current one when the text is the same.
                if (Same(currentDisplay, proposed.Raw))
                    continue;
                c.Differences.Add(new BulkImportDifference(field.Key, current, currentDisplay, null, proposed.Display,
                    proposed.Source, false, c.Issues.FirstOrDefault(i => i.FieldKey == field.Key)?.Message
                        ?? "This value cannot be used."));
                continue;
            }
            if (Same(current, proposed.Value))
                continue;

            var reason = LockReason(c, field, proposed, lookup);
            c.Differences.Add(new BulkImportDifference(field.Key, current, currentDisplay, proposed.Value, proposed.Display,
                proposed.Source, reason is null, reason));
        }
    }

    private static string? LockReason(BulkImportCandidate c, BulkImportField field, BulkImportFieldValue proposed, Lookup lookup)
    {
        if (field.ExistingLockReason is not null)
            return field.ExistingLockReason;
        if (c.Existing!.HasLeft)
            return "This person no longer works here.";
        if (c.Issues.FirstOrDefault(i => i.FieldKey == field.Key && i.Blocking) is { } issue)
            return issue.Message;

        if (Fields.EmergencyKeys.Contains(field.Key))
            return MissingFromGroup(c, Fields.EmergencyRequiredKeys, "emergency contact", lookup);
        if (Fields.BankKeys.Contains(field.Key))
            return MissingFromGroup(c, Fields.BankRequiredKeys, "bank account", lookup);

        switch (field.Key)
        {
            case Fields.Department:
                return "The department comes from the position. Choose a position in that department instead.";
            case Fields.EmployeeNumber when lookup.EmployeeByNumber(proposed.Value!) is { } owner && owner.Id != c.Existing.Id:
                return $"Employee number {proposed.Value} already belongs to {owner.FullName}.";
            case Fields.Position when !c.Existing.HasActivePosition:
            case Fields.ReportingManager when !c.Existing.HasActivePosition:
                return "This person has not accepted their invitation yet.";
            case Fields.Position when lookup.Position(proposed.Value) is { Available: 0 } full:
                return $"{full.Name} has no free place.";
            case Fields.ReportingManager when BulkImportRef.IsRecord(proposed.Value, out _):
                return "The new manager is not onboarded yet. Confirm them first, then change the manager.";
            default:
                return null;
        }
    }

    private static string? MissingFromGroup(
        BulkImportCandidate c, IReadOnlyList<string> required, string label, Lookup lookup)
    {
        var missing = required.Where(k => c.Value(k) is null && lookup.CurrentValue(c.Existing!, k).Value is null)
            .Select(k => Fields.Get(k).Label.ToLowerInvariant()).ToList();
        return missing.Count == 0 ? null : $"The {label} also needs: {string.Join(", ", missing)}.";
    }

    // ---- Shared ----------------------------------------------------------------------------------------------

    private static bool Same(string? a, string? b) =>
        string.Equals(a?.Trim() ?? "", b?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);

    private static string NormalizePhone(string text)
    {
        var digits = new string(text.Where(ch => char.IsAsciiDigit(ch) || ch == '+').ToArray());
        return digits.StartsWith("00", StringComparison.Ordinal) ? "+" + digits[2..] : digits;
    }

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^\+[1-9][0-9]{6,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    private sealed class Lookup
    {
        private readonly Dictionary<Guid, BulkImportEmployee> _employees;
        private readonly Dictionary<string, BulkImportEmployee> _byEmail = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, BulkImportEmployee> _byNumber = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, BulkImportCandidate> _candidates;
        private readonly Dictionary<(Guid RevisionId, string FieldKey), string?> _dateFormats = [];

        public Lookup(BulkImportReferenceData data, IReadOnlyList<BulkImportCandidate> candidates)
        {
            Data = data;
            Candidates = candidates;
            _employees = data.Employees.ToDictionary(e => e.Id);
            _candidates = candidates.ToDictionary(c => c.Record.Id);
            foreach (var employee in data.Employees)
            {
                if (employee.LegalEntityId == data.LegalEntityId)
                    _byEmail.TryAdd(employee.Email, employee);
                _byNumber.TryAdd(employee.EmployeeNumber, employee);
            }
        }

        public BulkImportReferenceData Data { get; }
        public IReadOnlyList<BulkImportCandidate> Candidates { get; }

        public BulkImportEmployee? Employee(Guid id) => _employees.GetValueOrDefault(id);
        public BulkImportEmployee? EmployeeByEmail(string email) => _byEmail.GetValueOrDefault(email);
        public BulkImportEmployee? EmployeeByNumber(string number) => _byNumber.GetValueOrDefault(number);

        public BulkImportDepartment? Department(string? reference) => Data.Departments.FirstOrDefault(d => d.Ref == reference);
        public BulkImportPosition? Position(string? reference) => Data.Positions.FirstOrDefault(p => p.Ref == reference);

        public BulkImportDepartment? FindDepartment(string text) =>
            Department(text) ?? Data.Departments.FirstOrDefault(d => Same(d.Name, text));

        /// <summary>The closest existing name, offered to HR and never applied by itself.</summary>
        public string? SuggestDepartment(string text) =>
            BulkOnboardingNameMatcher.FindBest(text, Data.Departments.Select(d => d.Name)) is { } match ? FindDepartment(match.Label)?.Ref : null;

        public string? SuggestPosition(string text, string? departmentRef) =>
            BulkOnboardingNameMatcher.FindBest(text, Data.Positions
                    .Where(p => departmentRef is null || p.DepartmentRef == departmentRef).Select(p => p.Name)) is { } match
                ? FindPosition(match.Label, departmentRef)?.Ref : null;

        public BulkImportPosition? FindPosition(string text, string? departmentRef)
        {
            var scope = departmentRef is null ? Data.Positions : Data.Positions.Where(p => p.DepartmentRef == departmentRef).ToList();
            return scope.FirstOrDefault(p => p.Ref == text) ?? scope.FirstOrDefault(p => Same(p.Name, text));
        }

        public BulkImportChoice? FindWorkMode(string? text) =>
            text is null ? null : Data.WorkModes.FirstOrDefault(m => Same(m.Value, text) || Same(m.Name, text));

        public BulkImportChoice? FindEmploymentType(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var normalized = BulkImportMappingSuggester.Normalize(text);
            return Data.EmploymentTypes.FirstOrDefault(t => BulkImportMappingSuggester.Normalize(t.Value) == normalized
                || BulkImportMappingSuggester.Normalize(t.Name) == normalized);
        }

        /// <summary>By reference, work email or employee number; never by name, which two people can share.</summary>
        public (string? Reference, string? Name, bool Left) FindPerson(string text)
        {
            var employee = BulkImportRef.IsLive(text, out var id) ? Employee(id) : EmployeeByEmail(text);
            if (employee is not null)
                return (employee.Id.ToString(), employee.FullName, employee.HasLeft);

            var inRun = BulkImportRef.IsRecord(text, out var recordId)
                ? _candidates.GetValueOrDefault(recordId)
                : Candidates.FirstOrDefault(c => Same(c.Value(Fields.WorkEmail), text));
            if (inRun is null && EmployeeByNumber(text) is { } numbered && numbered.LegalEntityId == Data.LegalEntityId)
                return (numbered.Id.ToString(), numbered.FullName, numbered.HasLeft);
            inRun ??= Candidates.FirstOrDefault(c => Same(c.Value(Fields.EmployeeNumber), text));

            if (inRun is null)
                return (null, null, false);
            return inRun.Existing is { } known
                ? (known.Id.ToString(), known.FullName, known.HasLeft)
                : (BulkImportRef.Record(inRun.Record.Id), inRun.Name, false);
        }

        public BulkImportCandidate? ManagerInRun(BulkImportCandidate c) =>
            BulkImportRef.IsRecord(c.Value(Fields.ReportingManager), out var id) ? _candidates.GetValueOrDefault(id) : null;

        public List<BulkImportEmployee> ActiveHolders(Guid positionId) =>
            Data.Employees.Where(e => e.PositionId == positionId && e.HasActivePosition).ToList();

        public bool ChecklistApplies(BulkImportChecklist checklist, BulkImportCandidate c) =>
            checklist.PositionId is { } positionId ? c.Value(Fields.Position) == positionId.ToString()
            : checklist.DepartmentId is not { } departmentId || c.Value(Fields.Department) == departmentId.ToString();

        /// <summary>The format every date of this column agrees on; null when they do not settle it.</summary>
        public string? DetectedDateFormat(BulkImportCandidate c, string fieldKey)
        {
            var key = (c.Row.RevisionId, fieldKey);
            if (_dateFormats.TryGetValue(key, out var known))
                return known;
            var column = c.Mapping.FirstOrDefault(m => m.FieldKey == fieldKey);
            var detected = column is null
                ? BulkImportDateFormats.None
                : BulkImportDates.Detect(Candidates.Where(x => x.Row.RevisionId == c.Row.RevisionId)
                    .Select(x => column.Index < x.Cells.Count ? x.Cells[column.Index] : null));
            return _dateFormats[key] = detected is BulkImportDateFormats.DayFirst or BulkImportDateFormats.MonthFirst ? detected : null;
        }

        public (string? Value, string? Display) CurrentValue(BulkImportEmployee e, string fieldKey)
        {
            static (string?, string?) Plain(string? value) => string.IsNullOrWhiteSpace(value) ? (null, null) : (value, value);
            switch (fieldKey)
            {
                case Fields.FirstName: return Plain(e.FirstName);
                case Fields.LastName: return Plain(e.LastName);
                case Fields.WorkEmail: return Plain(e.Email);
                case Fields.EmployeeNumber: return Plain(e.EmployeeNumber);
                case Fields.StartDate: return Plain(BulkImportDates.Format(e.HireDate));
                case Fields.Phone: return Plain(e.Phone);
                case Fields.DateOfBirth: return Plain(e.DateOfBirth is { } dob ? BulkImportDates.Format(dob) : null);
                case Fields.Gender: return Plain(e.Gender);
                case Fields.EmploymentType:
                    var code = Data.EmploymentTypeCodes.GetValueOrDefault(e.EmploymentTypeId);
                    return (code, Data.EmploymentTypes.FirstOrDefault(t => t.Value == code)?.Name);
                case Fields.WorkMode:
                    var mode = FindWorkMode(e.WorkModeId?.ToString());
                    return (mode?.Value, mode?.Name);
                case Fields.Position:
                    var position = Position(e.PositionId?.ToString());
                    return (position?.Ref, position?.Name);
                case Fields.Department:
                    var department = Department(Position(e.PositionId?.ToString())?.DepartmentRef);
                    return (department?.Ref, department?.Name);
                case Fields.ReportingManager:
                    return (e.ReportsToEmployeeId?.ToString(), e.ReportsToEmployeeId is { } managerId ? Employee(managerId)?.FullName : null);
                default:
                    return Plain(Data.Profiles.GetValueOrDefault(e.Id)?.GetValueOrDefault(fieldKey));
            }
        }
    }
}
