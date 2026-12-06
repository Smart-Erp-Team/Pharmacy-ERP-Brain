using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Api;

namespace PharmacyERP.UnitTests.Api.Middleware;

public class CorsPolicyConfigurationTests
{
    [Fact]
    public void DefaultCorsPolicy_InDevelopment_AllowsAnyOriginWithCredentials_WhenAllowedOriginsMissing()
    {
        var policy = ResolveDefaultPolicy(new Dictionary<string, string?>(), Environments.Development);

        Assert.NotNull(policy);
        Assert.True(policy.SupportsCredentials);
        Assert.False(policy.AllowAnyOrigin);
        Assert.True(policy.AllowAnyHeader);
        Assert.True(policy.AllowAnyMethod);
        Assert.True(policy.IsOriginAllowed("http://localhost:5173"));
        Assert.True(policy.IsOriginAllowed("https://tunnel-demo.trycloudflare.com"));
    }

    [Fact]
    public void DefaultCorsPolicy_InDevelopment_AllowsAnyOriginWithCredentials_WhenAllowedOriginsContainsWildcard()
    {
        var policy = ResolveDefaultPolicy(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = "*"
        }, Environments.Development);

        Assert.NotNull(policy);
        Assert.True(policy.SupportsCredentials);
        Assert.False(policy.AllowAnyOrigin);
        Assert.True(policy.AllowAnyHeader);
        Assert.True(policy.AllowAnyMethod);
        Assert.True(policy.IsOriginAllowed("http://localhost:3000"));
        Assert.True(policy.IsOriginAllowed("https://preview.pharmacy-erp.test"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultCorsPolicy_InProduction_FailsClosed_WhenAllowedOriginsMissingOrWildcard(bool includeWildcard)
    {
        var config = includeWildcard
            ? new Dictionary<string, string?> { ["Cors:AllowedOrigins:0"] = "*" }
            : new Dictionary<string, string?>();

        var policy = ResolveDefaultPolicy(config, Environments.Production);

        Assert.NotNull(policy);
        Assert.False(policy.SupportsCredentials);
        Assert.False(policy.AllowAnyOrigin);
        Assert.False(policy.IsOriginAllowed("http://localhost:5173"));
        Assert.False(policy.IsOriginAllowed("https://evil.example"));
    }

    [Fact]
    public void DefaultCorsPolicy_InProduction_RestrictsToConfiguredOrigins_WhenSpecificOriginsProvided()
    {
        var policy = ResolveDefaultPolicy(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = "https://erp.example.com",
            ["Cors:AllowedOrigins:1"] = "http://localhost:5173"
        }, Environments.Production);

        Assert.NotNull(policy);
        Assert.True(policy.SupportsCredentials);
        Assert.False(policy.AllowAnyOrigin);
        Assert.True(policy.AllowAnyHeader);
        Assert.True(policy.AllowAnyMethod);
        Assert.Contains("https://erp.example.com", policy.Origins);
        Assert.Contains("http://localhost:5173", policy.Origins);
        Assert.True(policy.IsOriginAllowed("https://erp.example.com"));
        Assert.True(policy.IsOriginAllowed("http://localhost:5173"));
        Assert.False(policy.IsOriginAllowed("https://unauthorized.example.com"));
    }

    [Fact]
    public async Task UsePharmacyErpMiddlewares_InDevelopment_HandlesCorsPreflightForTunnelAndLocalhost_BeforeRuntimeModeGuardAndAuth()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "*"
            })
            .Build();

        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(Environments.Development));
        services.AddLogging();
        services.AddSingleton(runtimeModeMock.Object);
        services.AddApiServices();

        using var provider = services.BuildServiceProvider();

        var appBuilder = new ApplicationBuilder(provider);
        appBuilder.UsePharmacyErpMiddlewares();
        var pipeline = appBuilder.Build();

        var context = new DefaultHttpContext
        {
            RequestServices = provider
        };
        context.Request.Method = HttpMethods.Options;
        context.Request.Path = "/api/v1/organizations";
        context.Request.Headers["Origin"] = "http://localhost:5173";
        context.Request.Headers["Access-Control-Request-Method"] = HttpMethods.Post;
        context.Request.Headers["Access-Control-Request-Headers"] = "Authorization, Idempotency-Key";

        await pipeline(context);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.Equal("http://localhost:5173", context.Response.Headers["Access-Control-Allow-Origin"].ToString());
        Assert.Equal("true", context.Response.Headers["Access-Control-Allow-Credentials"].ToString());
        Assert.Contains("Authorization", context.Response.Headers["Access-Control-Allow-Headers"].ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Idempotency-Key", context.Response.Headers["Access-Control-Allow-Headers"].ToString(), StringComparison.OrdinalIgnoreCase);
        runtimeModeMock.VerifyGet(x => x.CurrentMode, Times.Never);
    }

    [Fact]
    public async Task UsePharmacyErpMiddlewares_InProductionWithEmptyOrWildcardCors_DoesNotReflectOriginOrAllowCredentials()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "*"
            })
            .Build();

        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(Environments.Production));
        services.AddLogging();
        services.AddSingleton(runtimeModeMock.Object);
        services.AddApiServices();

        using var provider = services.BuildServiceProvider();

        var appBuilder = new ApplicationBuilder(provider);
        appBuilder.UsePharmacyErpMiddlewares();
        var pipeline = appBuilder.Build();

        var context = new DefaultHttpContext
        {
            RequestServices = provider
        };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/.well-known/jwks.json";
        context.Request.Headers["Origin"] = "https://evil.example";

        await pipeline(context);

        Assert.False(context.Response.Headers.ContainsKey("Access-Control-Allow-Origin"));
        Assert.False(context.Response.Headers.ContainsKey("Access-Control-Allow-Credentials"));
    }

    private static CorsPolicy? ResolveDefaultPolicy(IDictionary<string, string?> configValues, string environmentName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues)
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(environmentName));
        services.AddLogging();
        services.AddApiServices();

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<CorsOptions>>().Value;
        return options.GetPolicy(DependencyInjection.DefaultCorsPolicyName);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string environmentName) => EnvironmentName = environmentName;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "PharmacyERP.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
