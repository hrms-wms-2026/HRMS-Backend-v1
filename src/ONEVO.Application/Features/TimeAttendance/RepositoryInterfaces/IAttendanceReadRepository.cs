using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;

public interface IAttendanceReadRepository
{
    Task<AttendanceRecord?> GetRecordAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly date,
        CancellationToken ct = default);

    Task<AttendanceRecord?> GetTrackedRecordAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly date,
        CancellationToken ct = default);

    Task<AttendanceRecord?> GetAnyOpenRecordAsync(
        Guid tenantId,
        Guid employeeId,
        CancellationToken ct = default);

    /// <summary>The oldest session dated before <paramref name="beforeDate"/> that was clocked in and
    /// never clocked out - a forgotten clock-out from an earlier work day. Unlike
    /// <see cref="GetAnyOpenRecordAsync"/>, a session opened today does not hide it.</summary>
    Task<AttendanceRecord?> GetOldestOpenRecordBeforeAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly beforeDate,
        CancellationToken ct = default);

    Task<(IReadOnlyList<AttendanceRecord> Items, int TotalCount)> ListRecordsAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        int skip,
        int take,
        CancellationToken ct = default);

    /// <summary>Batched GetRecordAsync: one AttendanceRecord per employee for a single date,
    /// keyed by EmployeeId. Employees with no record for that date are simply absent from the
    /// result. Mirrors ListBreaksForEmployeesAsync's batching so a "today" read across a whole
    /// team never issues one query per employee.</summary>
    Task<IReadOnlyList<AttendanceRecord>> ListRecordsForDateAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly date,
        CancellationToken ct = default);

    /// <summary>Every stored daily record of the given employees with Date in [from, to], in one query (the
    /// Daily attendance register report). Days without a record are simply missing.</summary>
    Task<IReadOnlyList<AttendanceRecord>> ListRecordsForEmployeesAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);

    Task<IReadOnlyList<BreakRecord>> ListBreaksAsync(
        Guid tenantId,
        Guid employeeId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default);

    Task<IReadOnlyList<BreakRecord>> ListBreaksForEmployeesAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default);

    Task<bool> HasOpenBreakAsync(
        Guid tenantId,
        Guid employeeId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default);

    Task<BreakRecord?> GetOpenBreakTrackedAsync(
        Guid tenantId,
        Guid employeeId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default);

    Task<BreakRecord?> GetAnyOpenBreakTrackedAsync(
        Guid tenantId,
        Guid employeeId,
        CancellationToken ct = default);

    Task<int> SumCompletedBreakMinutesAsync(
        Guid tenantId,
        Guid employeeId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default);

    Task AddRecordAsync(AttendanceRecord record, CancellationToken ct = default);

    Task AddBreakAsync(BreakRecord record, CancellationToken ct = default);

    Task DeleteBreakAsync(Guid breakId, CancellationToken ct = default);

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, AttendanceHistoryEmployee>> ListEmployeeIdentitiesAsync(
        Guid tenantId,
        Guid legalEntityId,
        IReadOnlyCollection<Guid> employeeIds,
        CancellationToken ct = default);
}
