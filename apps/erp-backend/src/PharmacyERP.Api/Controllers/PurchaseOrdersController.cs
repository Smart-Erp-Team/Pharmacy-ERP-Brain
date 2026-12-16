namespace PharmacyERP.Api.Controllers;

/// <summary>
/// Minimal partial controller shell for purchasing order endpoints (<c>/api/v1/purchase-orders</c>).
/// Teammates add endpoints in separate partial files using <c>[FromServices]</c> injection;
/// do not repeat <c>[ApiController]</c>, <c>[Route]</c>, or <c>[Authorize]</c> on sibling partials.
/// </summary>
[ApiController]
[Route("api/v1/purchase-orders")]
[Authorize]
public partial class PurchaseOrdersController : ControllerBase
{
}
