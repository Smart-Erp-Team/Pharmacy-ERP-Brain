using Microsoft.Extensions.DependencyInjection;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 2 POS Sales Checkout,
/// Invoices, and Sales Returns services, avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class SalesCheckoutAndReturnsDependencyInjection
{
    public static IServiceCollection AddSalesCheckoutAndReturnsApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
