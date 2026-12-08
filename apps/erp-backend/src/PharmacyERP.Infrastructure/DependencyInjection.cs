using System.Security;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using PharmacyERP.Application.Features.Dashboard.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Auth;
using PharmacyERP.Infrastructure.BackgroundServices;
using PharmacyERP.Infrastructure.Extensions;
using PharmacyERP.Infrastructure.Persistence.Interceptors;
using PharmacyERP.Infrastructure.Persistence.Seeding;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Repositories.Catalog;
using PharmacyERP.Infrastructure.Persistence.Repositories.Dashboard;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.Repositories.Identity;
using PharmacyERP.Infrastructure.Persistence.UoW;
using PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;
using PharmacyERP.Infrastructure.Security;

namespace PharmacyERP.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        var dataProtectionBuilder = services.AddDataProtection()
            .SetApplicationName("PharmacyERP");
        if (!CanUseFileSystemDataProtectionKeys())
        {
            dataProtectionBuilder.UseEphemeralDataProtectionProvider();
        }

        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddSingleton<IRuntimeModeProvider, RuntimeModeProvider>();

        services.AddScoped<TenantRlsConnectionInterceptor>();

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Database connection string 'ConnectionStrings:DefaultConnection' is required and must be supplied via environment variables, user-secrets, or a secret vault.");
        }

        services.AddDbContext<PharmacyDbContext>((sp, options) =>
        {
            var rlsInterceptor = sp.GetRequiredService<TenantRlsConnectionInterceptor>();
            options.UseNpgsql(connectionString)
                   .AddInterceptors(rlsInterceptor);
        });

        services.AddHostedService<DatabaseSecurityStartupCheck>();
        services.AddScoped<IOutboxEventDispatcher, LoggingOutboxEventDispatcher>();
        if (configuration.GetValue<bool>("Outbox:WorkerEnabled", true))
        {
            services.AddHostedService<OutboxPublisherWorker>();
        }

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));

        services.AddScoped<IIdempotencyRepository, IdempotencyRepository>();
        services.AddScoped<IOutboxRepository, OutboxRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();

        services.AddScoped<IProductCategoryRepository, ProductCategoryRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IProductUomRepository, ProductUomRepository>();
        services.AddScoped<IProductReorderRuleRepository, ProductReorderRuleRepository>();

        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<IBranchRepository, BranchRepository>();
        services.AddScoped<IEmployeeRepository, EmployeeRepository>();
        services.AddScoped<IUserAccountRepository, UserAccountRepository>();
        services.AddScoped<IBranchEnrollmentRepository, BranchEnrollmentRepository>();
        services.AddSingleton<IEnrollmentTokenProtector, DataProtectionEnrollmentTokenProtector>();
        services.AddScoped<IUserRefreshTokenRepository, UserRefreshTokenRepository>();
        services.AddSingleton<JwksKeyProvider>();
        services.AddSingleton<IUserSecurityStampValidator, UserSecurityStampValidator>();
        services.AddScoped<Microsoft.AspNetCore.Identity.PasswordHasher<PharmacyERP.Domain.Entities.Identity.UserAccount>>();
        services.AddScoped<IPasswordHasherService, PasswordHasherService>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<IUserPasswordStore<UserAccount>, TenantUserStore>();
        // Repositories Registration
        services.AddScoped<IInventoryLocationRepository, InventoryLocationRepository>();
        services.AddScoped<IInventoryBatchRepository, InventoryBatchRepository>();
        services.AddScoped<IStockBalanceRepository, StockBalanceRepository>();
        services.AddScoped<IInventoryTxnRepository, InventoryTxnRepository>();

        // Cross-Module Services Registration
        services.AddScoped<IBranchDefaultLocationSeeder, BranchDefaultLocationSeeder>();
        services.AddScoped<INonLotBatchInitializer, NonLotBatchInitializer>();
        services.AddScoped<INonLotBatchInitializer2, NonLotBatchInitializer>();
        services.AddScoped<IProductInventoryUsageChecker, ProductInventoryUsageChecker>();
        services.AddScoped<IProductInventoryUsageChecker2, ProductInventoryUsageChecker>();

        // Development Data Seeder
        services.AddScoped<DevDatabaseSeeder>();

        // Stage 2 Modular Feature Registrations
        services.AddScoped<IDashboardOverviewRepository, DashboardOverviewRepository>();
        services.AddSalesDraftInfrastructureServices();
        services.AddSalesCheckoutAndReturnsInfrastructureServices();
        services.AddSyncInfrastructureServices(configuration);
        services.AddCanonicalStage2InfrastructureServices();

        // Stage 3 Modular Feature Registrations
        services.AddPurchasingCatalogAndOrdersInfrastructureServices();
        services.AddPurchasingReceivingAndReturnsInfrastructureServices();
        services.AddPurchasingPaymentsCanonicalAndSyncInfrastructureServices();

        return services;
    }

    private static bool CanUseFileSystemDataProtectionKeys()
    {
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return false;
            }

            var keyDir = Path.Combine(localAppData, "ASP.NET", "DataProtection-Keys");
            Directory.CreateDirectory(keyDir);

            // Guard against any pre-existing unreadable/corrupt XML key files poisoning the key ring.
            foreach (var xmlPath in Directory.EnumerateFiles(keyDir, "*.xml"))
            {
                XDocument.Load(xmlPath);
            }

            // Probe write+atomic-move strictly using non-.xml extensions so concurrent readers
            // never observe a transient probe file in FileSystemXmlRepository.GetAllElements().
            var probePath = Path.Combine(keyDir, $".probe-{Guid.NewGuid():N}.tmp");
            var targetPath = Path.Combine(keyDir, $".probe-{Guid.NewGuid():N}.tmp2");
            File.WriteAllText(probePath, "probe");
            File.Move(probePath, targetPath, overwrite: true);
            File.Delete(targetPath);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException or XmlException)
        {
            return false;
        }
    }
}
