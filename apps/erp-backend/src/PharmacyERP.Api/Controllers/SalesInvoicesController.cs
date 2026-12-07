using PharmacyERP.Api.Auth;
using PharmacyERP.Application.Features.Sales.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>Provides read-only search and detail access to issued sales invoices.</summary>
[ApiController]
[Route("api/v1/sales-invoices")]
[Authorize(Policy = AuthorizationPolicyNames.SalesReadAccess)]
public sealed class SalesInvoicesController : ControllerBase
{
    /// <summary>Lists issued invoices visible to the caller.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<SalesInvoiceSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetInvoices(
        [FromServices] ISalesInvoiceQueryService invoiceQueryService,
        [FromServices] ICurrentUser currentUser,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "invoice_no")] string? invoiceNo = null,
        [FromQuery(Name = "payment_status")] SalesPaymentStatus? paymentStatus = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var filter = new SalesInvoiceQueryFilter(branchId, invoiceNo, paymentStatus, fromDate, toDate, page, pageSize);
        var result = await invoiceQueryService.GetInvoicesAsync(filter, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>Computes aggregated sales invoice and return totals visible to the caller.</summary>
    [HttpGet("summary")]
    [ProducesResponseType(typeof(SalesInvoicesSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetSummary(
        [FromServices] ISalesInvoiceQueryService invoiceQueryService,
        [FromServices] ICurrentUser currentUser,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "invoice_no")] string? invoiceNo = null,
        [FromQuery(Name = "payment_status")] SalesPaymentStatus? paymentStatus = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        CancellationToken ct = default)
    {
        var filter = new SalesInvoiceSummaryFilter(branchId, invoiceNo, paymentStatus, fromDate, toDate);
        var result = await invoiceQueryService.GetSummaryAsync(filter, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>Gets an invoice with immutable lines, payments, and refunds.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SalesInvoiceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInvoiceById(Guid id,
        [FromServices] ISalesInvoiceQueryService invoiceQueryService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        var result = await invoiceQueryService.GetInvoiceByIdAsync(id, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }
}
