using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Leave.Balance.DTOs.Responses;

namespace ONEVO.Application.Features.Leave.Balance.Queries.GetMyLeaveWorkWindow;

/// <summary>The hours in force on <paramref name="Date"/> (default: today in the legal entity) for the caller, or for
/// <paramref name="EmployeeId"/> when booking leave on their behalf (needs leave:manage, like submitting on behalf).</summary>
public sealed record GetMyLeaveWorkWindowQuery(DateOnly? Date = null, Guid? EmployeeId = null)
    : IRequest<Result<LeaveWorkWindowResponse>>;
