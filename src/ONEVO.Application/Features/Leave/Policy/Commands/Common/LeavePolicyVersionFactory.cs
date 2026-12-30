using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Leave.Policy.Commands.Common;

/// <summary>A new version with everything saved next to it.</summary>
public sealed record LeavePolicyVersionDraft(
    LeavePolicyVersion Version,
    IReadOnlyList<LeavePolicyBlackoutPeriod> Blackouts,
    IReadOnlyList<LeavePolicyVersionApprover> Approvers);

public static class LeavePolicyVersionFactory
{
    public static LeavePolicyVersionDraft Create(
        Guid tenantId, Guid policyId, int versionNumber, DateOnly effectiveFrom, LeavePolicyRulesInput rules,
        Guid? actorId, DateTimeOffset now)
    {
        var version = new LeavePolicyVersion
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            LeavePolicyId = policyId,
            VersionNumber = versionNumber,
            EffectiveFrom = effectiveFrom,
            AmountHours = rules.AmountHours,
            AmountPeriod = rules.AmountPeriod,
            CarryForwardCapHours = rules.CarryForwardCapHours,
            CarryForwardExpiryMonths = rules.CarryForwardExpiryMonths,
            EligibleFrom = rules.EligibleFrom,
            EligibleAfterMonths = rules.EligibleFrom == LeaveEligibility.AfterMonths ? rules.EligibleAfterMonths : null,
            MinimumNoticeDays = rules.MinimumNoticeDays,
            MinRequestHours = rules.MinRequestHours,
            MaxRequestHours = rules.MaxRequestHours,
            MaxTeamAbsencePercent = rules.MaxTeamAbsencePercent,
            ApprovalMode = rules.ApprovalMode,
            CreatedAt = now,
            CreatedBy = actorId,
        };
        var blackouts = rules.Blackouts
            .Select(b => new LeavePolicyBlackoutPeriod
            {
                Id = SequentialGuid.NewId(),
                TenantId = tenantId,
                LeavePolicyVersionId = version.Id,
                StartDate = b.StartDate,
                EndDate = b.EndDate,
                Reason = string.IsNullOrWhiteSpace(b.Reason) ? null : b.Reason.Trim(),
            })
            .ToList();
        // No approval needed: there is nobody to ask, so steps left over from another mode are not kept.
        var approvers = (rules.ApprovalMode == LeaveApprovalModes.None ? [] : rules.Approvers)
            .Select((a, index) => new LeavePolicyVersionApprover
            {
                Id = SequentialGuid.NewId(),
                TenantId = tenantId,
                LeavePolicyVersionId = version.Id,
                SequenceOrder = index + 1,
                Kind = a.Kind,
                EmployeeId = a.EmployeeId,
            })
            .ToList();
        return new LeavePolicyVersionDraft(version, blackouts, approvers);
    }

    public static LeavePolicyRulesInput ToRules(
        LeavePolicyVersion version, IEnumerable<LeavePolicyBlackoutPeriod> blackouts, IEnumerable<LeavePolicyVersionApprover> approvers) =>
        new(
            version.AmountHours,
            version.AmountPeriod,
            version.CarryForwardCapHours,
            version.CarryForwardExpiryMonths,
            version.EligibleFrom,
            version.EligibleAfterMonths,
            version.MinimumNoticeDays,
            version.MinRequestHours,
            version.MaxRequestHours,
            version.MaxTeamAbsencePercent,
            version.ApprovalMode,
            blackouts.Select(b => new LeavePolicyBlackoutInput(b.StartDate, b.EndDate, b.Reason)).ToList(),
            approvers.OrderBy(a => a.SequenceOrder).Select(a => new LeavePolicyApproverInput(a.Kind, a.EmployeeId)).ToList());

    /// <summary>The version in force on <paramref name="date"/>, or null if none has started yet.</summary>
    public static LeavePolicyVersion? InForce(IEnumerable<LeavePolicyVersion> versions, DateOnly date) =>
        versions.Where(v => v.EffectiveFrom <= date).MaxBy(v => v.EffectiveFrom);
}
