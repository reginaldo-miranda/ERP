using System.Text;
using ERP.Application.Common.Interfaces;
using ERP.Application.Fiscal.Common;
using ERP.Domain.Core.Interfaces;
using ERP.Infrastructure.Data;
using ERP.Infrastructure.Data.Interceptors;
using ERP.Infrastructure.Identity;
using ERP.Infrastructure.Services;
using ERP.Infrastructure.Services.Compras;
using ERP.Infrastructure.Services.Fiscal;
using ERP.Application.Compras.Common;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace ERP.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Interceptors
        services.AddScoped<AuditableEntityInterceptor>();
        services.AddSingleton<MarketplaceEstoqueSyncInterceptor>();
        services.AddSingleton<MarketplaceNotaFiscalSyncInterceptor>();

        // DbContext
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=erp_db;Username=erp_user;Password=erp_P@ssw0rd_2026";

        services.AddDbContext<ApplicationDbContext>((sp, options) =>
        {
            options.UseNpgsql(connectionString);
            options.AddInterceptors(
                sp.GetRequiredService<AuditableEntityInterceptor>(),
                sp.GetRequiredService<MarketplaceEstoqueSyncInterceptor>(),
                sp.GetRequiredService<MarketplaceNotaFiscalSyncInterceptor>());
        });

        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ApplicationDbContext>());

        // Identity
        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequiredLength = 6;
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders();

        // Autenticação JWT
        var jwtSecretKey = configuration["JwtSettings:Secret"] ?? "ERP_Super_Secret_Key_2026_Enterprise_System_Token_Secret!";
        var key = Encoding.ASCII.GetBytes(jwtSecretKey);

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.RequireHttpsMetadata = false;
            options.SaveToken = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = false,
                ValidateAudience = false,
                ClockSkew = TimeSpan.Zero
            };
        });

        // Current User, Current Empresa, Identity & Jwt Services
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<ICurrentEmpresaService, CurrentEmpresaService>();
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IOfxParserService, OfxParserService>();

        // Módulo Fiscal e Compras (XML)
        services.AddScoped<ICalculoTributarioService, CalculoTributarioService>();
        services.AddScoped<ICertificadoDigitalService, CertificadoDigitalService>();
        services.AddScoped<FiscalService>();

        var apiNfeOptions = new ApiNfeOptions();
        configuration.GetSection(ApiNfeOptions.SectionName).Bind(apiNfeOptions);
        services.Configure<ApiNfeOptions>(configuration.GetSection(ApiNfeOptions.SectionName));

        if (apiNfeOptions.Enabled)
        {
            services.AddHttpClient<IFiscalService, ApiNfeFiscalService>(client =>
            {
                client.BaseAddress = new Uri(apiNfeOptions.BaseUrl.TrimEnd('/'));
                client.Timeout = TimeSpan.FromSeconds(apiNfeOptions.TimeoutSeconds > 0 ? apiNfeOptions.TimeoutSeconds : 30);
                if (!string.IsNullOrWhiteSpace(apiNfeOptions.ApiKey))
                {
                    client.DefaultRequestHeaders.Add("X-API-Key", apiNfeOptions.ApiKey);
                }
                client.DefaultRequestHeaders.Add("X-Sistema-Origem", "erp");
            });
            services.AddHostedService<ContingenciaNfeWorker>();
        }
        else
        {
            services.AddScoped<IFiscalService, FiscalService>();
        }

        services.AddHttpClient<IApiNfeSyncService, ApiNfeSyncService>(client =>
        {
            var baseUrl = string.IsNullOrWhiteSpace(apiNfeOptions.BaseUrl) ? "http://localhost:3333" : apiNfeOptions.BaseUrl.TrimEnd('/');
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(apiNfeOptions.TimeoutSeconds > 0 ? apiNfeOptions.TimeoutSeconds : 30);
            if (!string.IsNullOrWhiteSpace(apiNfeOptions.ApiKey))
            {
                client.DefaultRequestHeaders.Add("X-API-Key", apiNfeOptions.ApiKey);
            }
            client.DefaultRequestHeaders.Add("X-Sistema-Origem", "erp");
        });

        services.AddScoped<INfeXmlParserService, NfeXmlParserService>();

        // Serviços externos — ViaCEP e Busca de Imagens Web
        services.AddHttpClient<ICepService, ViaCepService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddHttpClient<ICnpjService, CnpjLookupService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddHttpClient<IWebImageSearchService, WebImageSearchService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddHttpClient<IProdutoLookupService, ProdutoLookupService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        // Integração com api_integracoes (Marketplaces)
        services.Configure<ERP.Infrastructure.Services.Marketplaces.ApiIntegracoesOptions>(
            configuration.GetSection(ERP.Infrastructure.Services.Marketplaces.ApiIntegracoesOptions.SectionName));

        services.AddHttpClient<ERP.Application.Marketplaces.IMarketplaceIntegracaoService, ERP.Infrastructure.Services.Marketplaces.MarketplaceIntegracaoService>((sp, client) =>
        {
            var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ERP.Infrastructure.Services.Marketplaces.ApiIntegracoesOptions>>().Value;
            client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/'));
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddSingleton<ERP.Infrastructure.Services.Marketplaces.MarketplaceEstoqueSyncBackgroundService>();
        services.AddSingleton<ERP.Application.Marketplaces.IMarketplaceEstoqueSyncNotifier>(sp =>
            sp.GetRequiredService<ERP.Infrastructure.Services.Marketplaces.MarketplaceEstoqueSyncBackgroundService>());

        services.AddSingleton<ERP.Infrastructure.Services.Marketplaces.MarketplaceNotaFiscalSyncBackgroundService>();
        services.AddSingleton<ERP.Application.Marketplaces.IMarketplaceNotaFiscalSyncNotifier>(sp =>
            sp.GetRequiredService<ERP.Infrastructure.Services.Marketplaces.MarketplaceNotaFiscalSyncBackgroundService>());

        return services;
    }
}
