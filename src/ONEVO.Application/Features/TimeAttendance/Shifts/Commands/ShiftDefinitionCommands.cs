using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts.Commands;

public sealed record ShiftHoursInput(TimeOnly Start, TimeOnly End, int BreakMinutes);

/// <summary>New hours from a date (today or later). Left out when the hours stay as they are.</summary>
public sealed record ShiftHoursChange(DateOnly From, TimeOnly Start, TimeOnly End, int BreakMinutes);

public sealed record CreateShiftCommand(Guid LegalEntityId, string Name, string Colour, ShiftHoursInput Hours, bool IsActive)
    : IRequest<Result<ShiftResponse>>;

public sealed record UpdateShiftCommand(Guid LegalEntityId, Guid ShiftId, string Name, string Colour, bool IsActive, ShiftHoursChange? Hours)
    : IRequest<Result<ShiftResponse>>;

public sealed record SetShiftActiveCommand(Guid LegalEntityId, Guid ShiftId, bool IsActive) : IRequest<Result<ShiftResponse>>;

internal static class ShiftRules
{
    public const string DuplicateName = "A shift with this name already exists.";
    public const string ShiftNotFound = "Shift not found.";
    public const string HoursInPast = "New times must apply from today or later.";

    public static void NameAndColour<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> name,
        System.Linq.Expressions.Expression<Func<T, string>> colour)
    {
        v.RuleFor(name).Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Enter a shift name.")
            .Must(n => (n?.Trim().Length ?? 0) <= 60).WithMessage("The name can have at most 60 characters.");
        v.RuleFor(colour).Must(c => ShiftColours.All.Contains(c)).WithMessage("Choose one of the listed colours.");
    }

    public static string? HoursProblem(TimeOnly start, TimeOnly end, int breakMinutes) =>
        end <= start ? "End time must be after the start time on the same date."
        : breakMinutes < 0 ? "Break can't be negative."
        : breakMinutes >= (end - start).TotalMinutes ? "Break must be shorter than the shift."
        : null;
}

public sealed class CreateShiftCommandValidator : AbstractValidator<CreateShiftCommand>
{
    public CreateShiftCommandValidator()
    {
        ShiftRules.NameAndColour(this, x => x.Name, x => x.Colour);
        RuleFor(x => x.Hours).Custom((h, context) =>
        {
            if (ShiftRules.HoursProblem(h.Start, h.End, h.BreakMinutes) is { } problem)
                context.AddFailure(problem);
        });
    }
}

public sealed class UpdateShiftCommandValidator : AbstractValidator<UpdateShiftCommand>
{
    public UpdateShiftCommandValidator()
    {
        ShiftRules.NameAndColour(this, x => x.Name, x => x.Colour);
        RuleFor(x => x.Hours).Custom((h, context) =>
        {
            if (h is not null && ShiftRules.HoursProblem(h.Start, h.End, h.BreakMinutes) is { } problem)
                context.AddFailure(problem);
        });
    }
}

public sealed class CreateShiftCommandHandler(
    ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts, ShiftChangeWriter writer, IDateTimeProvider clock)
    : IRequestHandler<CreateShiftCommand, Result<ShiftResponse>>
{
    public async Task<Result<ShiftResponse>> Handle(CreateShiftCommand request, CancellationToken ct)
    {
        var company = await access.ManageAsync(request.LegalEntityId, ct);
        if (!company.IsSuccess)
            return Result<ShiftResponse>.Failure(company.Error!, company.StatusCode ?? 400);

        try
        {
            return await writer.RunAsync(request.LegalEntityId, async token =>
            {
                var name = request.Name.Trim();
                var existing = await shifts.ListAsync(currentUser.TenantId, request.LegalEntityId, token);
                if (existing.Any(s => string.Equals(s.Shift.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return Result<ShiftResponse>.Conflict(ShiftRules.DuplicateName);

                var now = clock.UtcNow;
                var shift = new Shift
                {
                    Id = SequentialGuid.NewId(), TenantId = currentUser.TenantId, LegalEntityId = request.LegalEntityId, Name = name,
                    Colour = request.Colour, IsActive = request.IsActive, CreatedByUserId = currentUser.UserId, CreatedAt = now,
                };
                var time = new ShiftTime
                {
                    Id = SequentialGuid.NewId(), TenantId = currentUser.TenantId, ShiftId = shift.Id, EffectiveFrom = company.Value!.Today,
                    Start = request.Hours.Start, End = request.Hours.End, BreakMinutes = request.Hours.BreakMinutes,
                    CreatedByUserId = currentUser.UserId, CreatedAt = now,
                };
                shifts.Add(shift);
                shifts.Add(time);
                await shifts.SaveChangesAsync(token);
                return Result<ShiftResponse>.Success(
                    ShiftMapper.ToResponse(new ShiftDefinition(shift, [time]), company.Value.Today, 0));
            }, ct);
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<ShiftResponse>.Conflict(ShiftRules.DuplicateName);
        }
    }
}

public sealed class UpdateShiftCommandHandler(
    ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts, ShiftChangeWriter writer, IDateTimeProvider clock)
    : IRequestHandler<UpdateShiftCommand, Result<ShiftResponse>>
{
    public async Task<Result<ShiftResponse>> Handle(UpdateShiftCommand request, CancellationToken ct)
    {
        var allowed = await access.ManageAsync(request.LegalEntityId, ct);
        if (!allowed.IsSuccess)
            return Result<ShiftResponse>.Failure(allowed.Error!, allowed.StatusCode ?? 400);
        var company = allowed.Value!;
        if (request.Hours is { } hours && hours.From < company.Today)
            return Result<ShiftResponse>.Failure(ShiftRules.HoursInPast);

        try
        {
            return await writer.RunAsync(request.LegalEntityId, token => UpdateAsync(request, company, token), ct);
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<ShiftResponse>.Conflict(ShiftRules.DuplicateName);
        }
    }

    private async Task<Result<ShiftResponse>> UpdateAsync(UpdateShiftCommand request, ShiftCompany company, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var all = await shifts.ListAsync(tenantId, request.LegalEntityId, ct);
        var current = all.FirstOrDefault(s => s.Shift.Id == request.ShiftId);
        if (current is null)
            return Result<ShiftResponse>.NotFound(ShiftRules.ShiftNotFound);

        var name = request.Name.Trim();
        if (all.Any(s => s.Shift.Id != request.ShiftId && string.Equals(s.Shift.Name, name, StringComparison.OrdinalIgnoreCase)))
            return Result<ShiftResponse>.Conflict(ShiftRules.DuplicateName);

        var shift = current.Shift;
        shift.Name = name;
        shift.Colour = request.Colour;
        shift.IsActive = request.IsActive;
        shift.UpdatedAt = clock.UtcNow;
        shifts.Update(shift);

        var updated = request.Hours is null ? current : ChangeHours(current, request.Hours);
        if (request.Hours is { } hours && !SameHours(current.On(hours.From), updated.On(hours.From)))
            await TellAffectedAsync(current, updated, hours.From, company, ct);

        await shifts.SaveChangesAsync(ct);
        var onShift = await shifts.ListEmployeesOnShiftsAsync(tenantId, [shift.Id], company.Today, ct);
        return Result<ShiftResponse>.Success(ShiftMapper.ToResponse(updated, company.Today, onShift[shift.Id].Count));
    }

    /// <summary>The new hours apply from their date on and replace any change planned for that date or later. Earlier
    /// rows are never touched.</summary>
    private ShiftDefinition ChangeHours(ShiftDefinition shift, ShiftHoursChange hours)
    {
        foreach (var later in shift.Times.Where(t => t.EffectiveFrom > hours.From))
            shifts.Remove(later);

        var kept = shift.Times.Where(t => t.EffectiveFrom < hours.From).ToList();
        if (shift.Times.FirstOrDefault(t => t.EffectiveFrom == hours.From) is { } sameDay)
        {
            var changed = NewRow(sameDay.Id, sameDay.CreatedByUserId, sameDay.CreatedAt);
            shifts.Update(changed);
            return new ShiftDefinition(shift.Shift, [.. kept, changed]);
        }
        var row = NewRow(SequentialGuid.NewId(), currentUser.UserId, clock.UtcNow);
        shifts.Add(row);
        return new ShiftDefinition(shift.Shift, [.. kept, row]);

        ShiftTime NewRow(Guid id, Guid by, DateTimeOffset at) => new()
        {
            Id = id, TenantId = currentUser.TenantId, ShiftId = shift.Shift.Id, EffectiveFrom = hours.From, Start = hours.Start,
            End = hours.End, BreakMinutes = hours.BreakMinutes, CreatedByUserId = by, CreatedAt = at,
        };
    }

    private async Task TellAffectedAsync(
        ShiftDefinition before, ShiftDefinition after, DateOnly from, ShiftCompany company, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var affected = (await shifts.ListEmployeesOnShiftsAsync(tenantId, [after.Shift.Id], from, ct))[after.Shift.Id];
        if (affected.Count == 0)
            return;
        string Text(ShiftTime t) => $"{after.Shift.Name} {ShiftText.Hours(t.Start, t.End)}, {t.BreakMinutes} min break";
        var people = await shifts.ListPeopleAsync(tenantId, company.Id, affected, ct);
        foreach (var person in people)
        {
            writer.AddHistory(person.Id, ShiftAssignmentChange.KindTimes, Text(before.On(from)), Text(after.On(from)), from, null);
            await writer.NotifyAsync(person, from, Text(after.On(from)), ct);
        }
    }

    private static bool SameHours(ShiftTime a, ShiftTime b) =>
        a.Start == b.Start && a.End == b.End && a.BreakMinutes == b.BreakMinutes;
}

public sealed class SetShiftActiveCommandHandler(
    ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts, ShiftChangeWriter writer, IDateTimeProvider clock)
    : IRequestHandler<SetShiftActiveCommand, Result<ShiftResponse>>
{
    public async Task<Result<ShiftResponse>> Handle(SetShiftActiveCommand request, CancellationToken ct)
    {
        var company = await access.ManageAsync(request.LegalEntityId, ct);
        if (!company.IsSuccess)
            return Result<ShiftResponse>.Failure(company.Error!, company.StatusCode ?? 400);

        return await writer.RunAsync(request.LegalEntityId, async token =>
        {
            var tenantId = currentUser.TenantId;
            var current = (await shifts.ListAsync(tenantId, request.LegalEntityId, token)).FirstOrDefault(s => s.Shift.Id == request.ShiftId);
            if (current is null)
                return Result<ShiftResponse>.NotFound(ShiftRules.ShiftNotFound);

            current.Shift.IsActive = request.IsActive;
            current.Shift.UpdatedAt = clock.UtcNow;
            shifts.Update(current.Shift);
            await shifts.SaveChangesAsync(token);
            var onShift = await shifts.ListEmployeesOnShiftsAsync(tenantId, [request.ShiftId], company.Value!.Today, token);
            return Result<ShiftResponse>.Success(
                ShiftMapper.ToResponse(current, company.Value.Today, onShift[request.ShiftId].Count));
        }, ct);
    }
}

internal static class ShiftMapper
{
    public static ShiftResponse ToResponse(ShiftDefinition shift, DateOnly today, int? employees)
    {
        var now = shift.On(today);
        return new ShiftResponse(
            shift.Shift.Id, shift.Shift.Name, shift.Shift.Colour, shift.Shift.IsActive, now.Start, now.End, now.BreakMinutes,
            shift.Times.Where(t => t.EffectiveFrom > today && t.Id != now.Id)
                .Select(t => new ShiftUpcomingTimes(t.EffectiveFrom, t.Start, t.End, t.BreakMinutes)).ToList(),
            employees);
    }
}
