namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Evaluates Stage 2 sales return policy rules: branch authorization, <c>BranchLocal</c> original-branch
/// enforcement, the 14-day return window in the organization's IANA timezone, and distinct approver
/// separation-of-duties / role / branch-scope eligibility (Blueprint §6.4, §8.9.9, §9.1).
/// </summary>
public sealed class SalesReturnPolicyEvaluator
{
    public const int ReturnWindowDays = 14;

    private readonly ISalesReturnWriteRepository _returnWriteRepo;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _dateTimeProvider;

    public SalesReturnPolicyEvaluator(
        ISalesReturnWriteRepository returnWriteRepo,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider dateTimeProvider)
    {
        ArgumentNullException.ThrowIfNull(returnWriteRepo);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(runtimeMode);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);

        _returnWriteRepo = returnWriteRepo;
        _currentUser = currentUser;
        _runtimeMode = runtimeMode;
        _dateTimeProvider = dateTimeProvider;
    }

    /// <summary>
    /// Validates whether the current user and optional approving employee are permitted to process
    /// a return against <paramref name="invoice"/> on the organization's current business date.
    /// </summary>
    public async Task<Result> EvaluateAsync(
        Guid organizationId,
        SalesInvoice invoice,
        string organizationTimeZoneId,
        Guid receiverEmployeeId,
        Guid? approvedByEmployeeId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(invoice);

        if (string.IsNullOrWhiteSpace(organizationTimeZoneId))
        {
            throw new ArgumentException("Organization time zone ID is required.", nameof(organizationTimeZoneId));
        }

        if (receiverEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("ReceiverEmployeeId cannot be empty.", nameof(receiverEmployeeId));
        }

        // Enforce branch access and BranchLocal original-branch lock before revealing policy dates or approver state.
        if (!_currentUser.CanAccessBranch(invoice.BranchId))
        {
            return Result.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal
            && (!_runtimeMode.EnrolledBranchId.HasValue || invoice.BranchId != _runtimeMode.EnrolledBranchId.Value))
        {
            return Result.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                "Sales returns must be processed at the original invoice branch.");
        }

        // Convert the invoice issuance instant into the organization's IANA timezone so midnight boundaries match local business dates.
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(organizationTimeZoneId);
        var issuedBusinessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(invoice.IssuedAt, timeZone).Date);
        var currentBusinessDate = _dateTimeProvider.GetOrganizationBusinessDate(organizationTimeZoneId);

        if (currentBusinessDate > issuedBusinessDate.AddDays(ReturnWindowDays))
        {
            return Result.Failure(
                ErrorCode.VALIDATION_ERROR,
                "Sales return window of 14 days has expired.",
                [new ApiErrorDetailDto("invoice_id", "Sales return window of 14 days has expired.")]);
        }

        if (!approvedByEmployeeId.HasValue)
        {
            return Result.Success();
        }

        if (approvedByEmployeeId.Value == Guid.Empty)
        {
            return Result.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("approved_by_employee_id", "ApprovedByEmployeeId cannot be empty when supplied.")]);
        }

        // Separation of duties: the receiving employee cannot self-approve a sales return.
        if (approvedByEmployeeId.Value == receiverEmployeeId)
        {
            return Result.Failure(
                ErrorCode.VALIDATION_ERROR,
                "The approving employee must differ from the receiving employee; self-approval is forbidden.",
                [
                    new ApiErrorDetailDto(
                        "approved_by_employee_id",
                        "The approving employee must differ from the receiving employee; self-approval is forbidden.")
                ]);
        }

        var approver = await _returnWriteRepo.GetApproverCandidateAsync(organizationId, approvedByEmployeeId.Value, ct);

        // An approver may belong to a different home branch as long as they are active Admin/Pharmacist with access to invoice.BranchId.
        if (approver is null
            || !approver.IsEmployeeActive
            || !approver.IsUserActive
            || approver.Role is not (UserRole.Admin or UserRole.Pharmacist)
            || !(approver.BranchScope == BranchScope.ALL || approver.AssignedBranchIds.Contains(invoice.BranchId)))
        {
            return Result.Failure(
                ErrorCode.FORBIDDEN,
                "The specified approving employee is not authorized to approve sales returns for this branch.");
        }

        return Result.Success();
    }
}
