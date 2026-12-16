namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Aggregate root representing a branch-scoped return of received goods back to a supplier.
/// Lines may only be added while <see cref="VendorReturnStatus.DRAFT"/>; posting locks the document
/// and records <see cref="PostedAt"/>.
/// </summary>
public sealed class VendorReturn
{
    private readonly List<VendorReturnLine> _lines = new();

    public Guid VendorReturnId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid SupplierId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid CreatedByEmployeeId { get; private set; }

    public string ReturnNo { get; private set; } = string.Empty;

    public VendorReturnStatus Status { get; private set; }

    public string ReasonCode { get; private set; } = string.Empty;

    public string? Note { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public long RowVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public IReadOnlyCollection<VendorReturnLine> Lines => _lines.AsReadOnly();

    private VendorReturn()
    {
    }

    /// <summary>
    /// Creates a new <see cref="VendorReturnStatus.DRAFT"/> vendor return header.
    /// </summary>
    public static VendorReturn CreateDraft(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        Guid createdByEmployeeId,
        string returnNo,
        string reasonCode,
        string idempotencyKey,
        string? note = null,
        DateTimeOffset? createdAt = null,
        Guid? vendorReturnId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (createdByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("CreatedByEmployeeId cannot be empty.", nameof(createdByEmployeeId));
        }

        if (vendorReturnId.HasValue && vendorReturnId.Value == Guid.Empty)
        {
            throw new ArgumentException("VendorReturnId cannot be empty when supplied.", nameof(vendorReturnId));
        }

        string normalizedReturnNo = NormalizeRequiredText(returnNo, 40, nameof(returnNo), "ReturnNo");
        string normalizedReasonCode = NormalizeRequiredText(reasonCode, 40, nameof(reasonCode), "ReasonCode");
        string normalizedIdempotencyKey = NormalizeRequiredText(idempotencyKey, 100, nameof(idempotencyKey), "IdempotencyKey");
        string? normalizedNote = NormalizeOptionalNote(note);

        return new VendorReturn
        {
            VendorReturnId = vendorReturnId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            SupplierId = supplierId,
            BranchId = branchId,
            CreatedByEmployeeId = createdByEmployeeId,
            ReturnNo = normalizedReturnNo,
            Status = VendorReturnStatus.DRAFT,
            ReasonCode = normalizedReasonCode,
            Note = normalizedNote,
            IdempotencyKey = normalizedIdempotencyKey,
            RowVersion = 1L,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
            PostedAt = null
        };
    }

    /// <summary>
    /// Adds a validated line to a <see cref="VendorReturnStatus.DRAFT"/> vendor return after verifying
    /// organization, return header, and branch ownership.
    /// </summary>
    public void AddLine(VendorReturnLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (Status != VendorReturnStatus.DRAFT)
        {
            throw new PurchasingDomainException(
                $"Cannot add lines to a vendor return in status '{Status}'.");
        }

        if (line.OrganizationId != OrganizationId
            || line.VendorReturnId != VendorReturnId
            || line.BranchId != BranchId)
        {
            throw new PurchasingDomainException(
                "Vendor return line must match the vendor return's organization, vendor return, and branch identifiers.");
        }

        if (_lines.Any(existing => existing.VendorReturnLineId == line.VendorReturnLineId))
        {
            throw new PurchasingDomainException("Duplicate VendorReturnLineId detected on vendor return.");
        }

        _lines.Add(line);
        RowVersion++;
    }

    /// <summary>
    /// Updates header reason/note and replaces all lines on a <see cref="VendorReturnStatus.DRAFT"/> vendor return.
    /// </summary>
    public void UpdateDraftHeaderAndLines(string reasonCode, string? note, IEnumerable<VendorReturnLine> newLines)
    {
        if (Status != VendorReturnStatus.DRAFT)
        {
            throw new PurchasingDomainException(
                $"Cannot update header and lines when vendor return is in status '{Status}'.");
        }

        string normalizedReasonCode = NormalizeRequiredText(reasonCode, 40, nameof(reasonCode), "ReasonCode");
        string? normalizedNote = NormalizeOptionalNote(note);

        ArgumentNullException.ThrowIfNull(newLines);

        // Materialize before clearing _lines so callers passing a filtered view of current Lines do not break.
        var materializedLines = newLines.ToList();
        if (materializedLines.Count == 0)
        {
            throw new PurchasingDomainException("A vendor return must contain at least one line.");
        }

        if (materializedLines.Any(line => line is null))
        {
            throw new PurchasingDomainException("Vendor return lines cannot contain null entries.");
        }

        var seenLineIds = new HashSet<Guid>();
        foreach (var line in materializedLines)
        {
            if (line.OrganizationId != OrganizationId
                || line.VendorReturnId != VendorReturnId
                || line.BranchId != BranchId)
            {
                throw new PurchasingDomainException(
                    "Vendor return line must match the vendor return's organization, vendor return, and branch identifiers.");
            }

            if (!seenLineIds.Add(line.VendorReturnLineId))
            {
                throw new PurchasingDomainException("Duplicate VendorReturnLineId detected on vendor return.");
            }
        }

        ReasonCode = normalizedReasonCode;
        Note = normalizedNote;
        _lines.Clear();
        _lines.AddRange(materializedLines);
        RowVersion++;
    }

    /// <summary>
    /// Transitions a <see cref="VendorReturnStatus.DRAFT"/> vendor return to <see cref="VendorReturnStatus.CANCELLED"/>.
    /// </summary>
    public void Cancel()
    {
        if (Status != VendorReturnStatus.DRAFT)
        {
            throw new PurchasingDomainException(
                $"Cannot cancel a vendor return in status '{Status}'.");
        }

        Status = VendorReturnStatus.CANCELLED;
        RowVersion++;
    }

    /// <summary>
    /// Transitions a populated <see cref="VendorReturnStatus.DRAFT"/> vendor return to <see cref="VendorReturnStatus.POSTED"/>.
    /// </summary>
    public void Post(DateTimeOffset postedAt)
    {
        if (Status != VendorReturnStatus.DRAFT)
        {
            throw new PurchasingDomainException(
                $"Cannot post a vendor return in status '{Status}'.");
        }

        if (_lines.Count == 0)
        {
            throw new PurchasingDomainException("Cannot post a vendor return that has no lines.");
        }

        Status = VendorReturnStatus.POSTED;
        PostedAt = postedAt;
        RowVersion++;
    }

    private static string NormalizeRequiredText(string value, int maxLength, string paramName, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{label} is required.", paramName);
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{label} cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }

    private static string? NormalizeOptionalNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }

        string trimmed = note.Trim();
        if (trimmed.Length > 500)
        {
            throw new ArgumentException("Note cannot exceed 500 characters.", nameof(note));
        }

        return trimmed;
    }
}
