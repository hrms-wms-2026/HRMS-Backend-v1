using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts.Commands;

/// <summary>Shows what an assignment would do to each person. Writes nothing.</summary>
public sealed record PreviewShiftAssignmentCommand(
    Guid LegalEntityId, Guid? ShiftId, IReadOnlyList<int> WorkingDays, DateOnly StartsOn, DateOnly? EndsOn,
    IReadOnlyList<Guid> EmployeeIds) : IRequest<Result<ShiftPreviewResponse>>, IShiftAssignmentInput;

/// <summary>Saves the reviewed assignment for everyone together, or for no one.</summary>
public sealed record AssignShiftCommand(
    Guid LegalEntityId, Guid? ShiftId, IReadOnlyList<int> WorkingDays, DateOnly StartsOn, DateOnly? EndsOn,
    IReadOnlyList<ShiftAssignmentRow> Employees) : IRequest<Result<ShiftAssignmentResponse>>, IShiftAssignmentInput;

/// <summary>Changes one person's shift on one day; no shift means Off.</summary>
public sealed record SetShiftDayCommand(Guid LegalEntityId, Guid EmployeeId, DateOnly Date, Guid? ShiftId) : IRequest<Result<Unit>>;

/// <summary>Takes a one-day change back.</summary>
public sealed record ClearShiftDayCommand(Guid LegalEntityId, Guid EmployeeId, DateOnly Date) : IRequest<Result<Unit>>;

internal sealed class ShiftAssignmentInputRules : AbstractValidator<IShiftAssignmentInput>
{
    public const int MaxPeople = 500;
    private static readonly DateOnly LastDate = new(2100, 1, 1);

    public ShiftAssignmentInputRules()
    {
        RuleFor(x => x.StartsOn).Must(d => d != default && d < LastDate).WithMessage("Choose a start date.");
        RuleFor(x => x.EndsOn).Must((x, end) => end is not { } e || (e >= x.StartsOn && e < LastDate))
            .WithMessage("The end date must be on or after the start date.");
        RuleFor(x => x.EndsOn).Null().When(x => x.ShiftId is null)
            .WithMessage("Company hours can't have an end date. Choose a shift or No end date.");
        RuleFor(x => x.WorkingDays).NotEmpty().When(x => x.ShiftId is not null).WithMessage("Choose at least one working day.");
        RuleForEach(x => x.WorkingDays).InclusiveBetween(1, 7)
            .WithMessage("Working days must be between 1 (Monday) and 7 (Sunday).").OverridePropertyName("WorkingDays");
    }
}

public sealed class PreviewShiftAssignmentCommandValidator : AbstractValidator<PreviewShiftAssignmentCommand>
{
    public PreviewShiftAssignmentCommandValidator()
    {
        Include(new ShiftAssignmentInputRules());
        RuleFor(x => x.EmployeeIds).NotEmpty().WithMessage("Choose at least one person.")
            .Must(ids => ids.Count <= ShiftAssignmentInputRules.MaxPeople)
            .WithMessage($"Assign at most {ShiftAssignmentInputRules.MaxPeople} people at a time.");
    }
}

public sealed class AssignShiftCommandValidator : AbstractValidator<AssignShiftCommand>
{
    public AssignShiftCommandValidator()
    {
        Include(new ShiftAssignmentInputRules());
        RuleFor(x => x.Employees).NotEmpty().WithMessage("Choose at least one person.")
            .Must(rows => rows.Count <= ShiftAssignmentInputRules.MaxPeople)
            .WithMessage($"Assign at most {ShiftAssignmentInputRules.MaxPeople} people at a time.")
            .Must(rows => rows.Select(r => r.EmployeeId).Distinct().Count() == rows.Count)
            .WithMessage("Each person can be in the list only once.");
        RuleForEach(x => x.Employees).ChildRules(row =>
        {
            row.RuleFor(r => r.Version).NotEmpty().MaximumLength(64);
            row.RuleFor(r => r.Days).Must(days => days.Count <= 62 && days.Select(d => d.Date).Distinct().Count() == days.Count)
                .WithMessage("Each day can be changed only once.");
        });
    }
}

public sealed class PreviewShiftAssignmentCommandHandler(IShiftAccess access, ShiftAssignmentService service)
    : IRequestHandler<PreviewShiftAssignmentCommand, Result<ShiftPreviewResponse>>
{
    public async Task<Result<ShiftPreviewResponse>> Handle(PreviewShiftAssignmentCommand request, CancellationToken ct)
    {
        var company = await access.ManageAsync(request.LegalEntityId, ct);
        return company.IsSuccess
            ? await service.PreviewAsync(company.Value!, request, request.EmployeeIds, ct)
            : Result<ShiftPreviewResponse>.Failure(company.Error!, company.StatusCode ?? 400);
    }
}

public sealed class AssignShiftCommandHandler(IShiftAccess access, ShiftAssignmentService service)
    : IRequestHandler<AssignShiftCommand, Result<ShiftAssignmentResponse>>
{
    public async Task<Result<ShiftAssignmentResponse>> Handle(AssignShiftCommand request, CancellationToken ct)
    {
        var company = await access.ManageAsync(request.LegalEntityId, ct);
        return company.IsSuccess
            ? await service.SaveAsync(company.Value!, request, request.Employees, ct)
            : Result<ShiftAssignmentResponse>.Failure(company.Error!, company.StatusCode ?? 400);
    }
}

public sealed class SetShiftDayCommandHandler(IShiftAccess access, ShiftDayService days) : IRequestHandler<SetShiftDayCommand, Result<Unit>>
{
    public Task<Result<Unit>> Handle(SetShiftDayCommand request, CancellationToken ct) =>
        days.ChangeAsync(access, request.LegalEntityId, request.EmployeeId, request.Date, new ShiftDayEdit(request.Date, request.ShiftId), ct);
}

public sealed class ClearShiftDayCommandHandler(IShiftAccess access, ShiftDayService days) : IRequestHandler<ClearShiftDayCommand, Result<Unit>>
{
    public Task<Result<Unit>> Handle(ClearShiftDayCommand request, CancellationToken ct) =>
        days.ChangeAsync(access, request.LegalEntityId, request.EmployeeId, request.Date, null, ct);
}

/// <summary>Sets or takes back one person's one-day change.</summary>
public sealed class ShiftDayService(
    ICurrentUser currentUser, IShiftRepository repository, ShiftScheduleReader reader, ShiftChangeWriter writer, IDateTimeProvider clock)
{
    public const string PastDate = "Past dates can't be changed.";
    public const string NotEmployed = "This person isn't employed on this date.";

    public async Task<Result<Unit>> ChangeAsync(
        IShiftAccess access, Guid legalEntityId, Guid employeeId, DateOnly date, ShiftDayEdit? edit, CancellationToken ct)
    {
        var allowed = await access.ManageAsync(legalEntityId, ct);
        if (!allowed.IsSuccess)
            return Result<Unit>.Failure(allowed.Error!, allowed.StatusCode ?? 400);
        var company = allowed.Value!;
        if (date < company.Today)
            return Result<Unit>.Failure(PastDate);

        return await writer.RunAsync(legalEntityId, async token =>
        {
            var person = (await repository.ListPeopleAsync(currentUser.TenantId, legalEntityId, [employeeId], token)).FirstOrDefault();
            if (person is null)
                return Result<Unit>.NotFound("Employee not found.");
            if (!person.IsEmployedOn(date))
                return Result<Unit>.Failure(NotEmployed);

            var set = await reader.LoadAsync(legalEntityId, [employeeId], token);
            var rows = set.Of(employeeId);
            var existing = rows.Overrides.FirstOrDefault(o => o.IsDay && o.StartsOn == date);
            if (edit?.ShiftId is Guid shiftId && existing?.ShiftId != shiftId
                && ShiftAssignmentService.CheckAssignable(set, company, shiftId) is { } problem)
                return Result<Unit>.UnprocessableEntity(problem);
            if (edit is null ? existing is null : existing is not null && existing.ShiftId == edit.ShiftId)
                return Result<Unit>.Success(Unit.Value);

            var others = rows.Overrides.Where(o => o != existing).ToList();
            var before = Label(rows);
            if (edit is null)
                repository.Remove(existing!);
            else
            {
                var row = new EmployeeShiftOverride
                {
                    Id = existing?.Id ?? SequentialGuid.NewId(), TenantId = currentUser.TenantId, EmployeeId = employeeId,
                    Kind = EmployeeShiftOverride.KindDay, StartsOn = date, EndsOn = date, ShiftId = edit.ShiftId,
                    CreatedByUserId = existing?.CreatedByUserId ?? currentUser.UserId, CreatedAt = existing?.CreatedAt ?? clock.UtcNow,
                    UpdatedAt = existing is null ? null : clock.UtcNow,
                };
                others.Add(row);
                if (existing is null)
                    repository.Add(row);
                else
                    repository.Update(row);
            }

            var after = Label(rows with { Overrides = others });
            writer.AddHistory(
                employeeId, ShiftAssignmentChange.KindDay, before, after, date, date, edit is null ? "One-day change removed" : null);
            await writer.NotifyAsync(person, date, $"{after}, this day only", token);
            await repository.SaveChangesAsync(token);
            return Result<Unit>.Success(Unit.Value);

            string Label(ShiftPersonRows r)
            {
                var schedule = set.Lookup(r).For(employeeId, company.LegalEntity, date);
                return schedule.IsWorkingOn(date) ? ShiftText.NameWithHours(schedule) : ShiftText.Off;
            }
        }, ct);
    }
}
