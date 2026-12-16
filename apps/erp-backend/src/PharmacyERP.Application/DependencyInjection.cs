using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Catalog.Services.Implementations;
using PharmacyERP.Application.Features.Dashboard.Services.Implementations;
using PharmacyERP.Application.Features.Dashboard.Services.Interfaces;
using PharmacyERP.Application.Features.Identity.Services.Implementations;
using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Inventory.Services.Implementations;

namespace PharmacyERP.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<IIdempotencyService, IdempotencyService>();
        services.AddScoped<IOutboxService, OutboxService>();
        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<ICanonicalCapabilitiesService, CanonicalCapabilitiesService>();
        services.AddScoped<IOrganizationProvisioningService, OrganizationProvisioningService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IBranchService, BranchService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IUserManagementAuthorizer, UserManagementAuthorizer>();
        services.AddScoped<IUserService, UserService>();

        // Catalog Services
        services.AddScoped<IProductCategoryService, ProductCategoryService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IProductUomService, ProductUomService>();
        services.AddScoped<IReorderRuleService, ReorderRuleService>();
        services.AddScoped<ICanonicalCatalogService, CanonicalCatalogService>();

        // Temporary Cross-Module Initializers / Checkers (fallback until Inventory module is implemented)
        services.TryAddScoped<INonLotBatchInitializer, TemporaryNonLotBatchInitializer>();
        services.TryAddScoped<IProductInventoryUsageChecker, TemporaryProductInventoryUsageChecker>();

        // Inventory Application Services
        services.AddScoped<IInventoryLocationService, InventoryLocationService>();
        services.AddScoped<IInventoryQueryService, InventoryQueryService>();
        services.AddScoped<IInventoryAdjustmentService, InventoryAdjustmentService>();
        services.AddScoped<ICanonicalInventoryService, CanonicalInventoryService>();

        // Stage 2 Modular Feature Registrations
        services.AddScoped<IDashboardOverviewService, DashboardOverviewService>();
        services.AddSalesDraftApplicationServices();
        services.AddSalesCheckoutAndReturnsApplicationServices();
        services.AddSyncApplicationServices();
        services.AddCanonicalStage2ApplicationServices();

        // Stage 3 Modular Feature Registrations
        services.AddPurchasingCatalogAndOrdersApplicationServices();
        services.AddPurchasingReceivingAndReturnsApplicationServices();
        services.AddPurchasingPaymentsCanonicalAndSyncApplicationServices();

        return services;
    }
}
