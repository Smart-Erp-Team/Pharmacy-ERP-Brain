namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 2 POS Sales Checkout,
/// Invoices, and Sales Returns repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class SalesCheckoutAndReturnsDependencyInjection
{
    public static IServiceCollection AddSalesCheckoutAndReturnsInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
