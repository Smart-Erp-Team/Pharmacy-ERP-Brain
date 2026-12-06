using Microsoft.Extensions.DependencyInjection;
using PharmacyERP.Application.Features.Sales.Services.Implementations;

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

        services.AddScoped<IFefoAllocationService, FefoAllocationService>();
        services.AddScoped<ISalesCheckoutService, SalesCheckoutService>();
        services.AddScoped<SalesReturnPolicyEvaluator>();
        services.AddScoped<SalesReturnAllocationAndRefundCalculator>();
        services.AddScoped<ISalesReturnService, SalesReturnService>();

        return services;
    }
}
