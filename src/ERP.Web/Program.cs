using ERP.Application;
using ERP.Infrastructure;
using ERP.Infrastructure.Data;
using ERP.Infrastructure.Identity;
using ERP.Web.Components;
using ERP.Web.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

var ptBrCulture = new System.Globalization.CultureInfo("pt-BR");
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = ptBrCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = ptBrCulture;

// Adicionar Serviços das Camadas Clean Architecture
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddHostedService<ERP.Infrastructure.Services.VencimentoNotificacaoService>();
builder.Services.AddHostedService<ERP.Infrastructure.Services.EstoqueNotificacaoService>();
builder.Services.AddHostedService<ERP.Infrastructure.Services.Marketplaces.MarketplacePedidosSyncBackgroundService>();
builder.Services.AddHostedService(sp =>
    sp.GetRequiredService<ERP.Infrastructure.Services.Marketplaces.MarketplaceEstoqueSyncBackgroundService>());
builder.Services.AddHostedService(sp =>
    sp.GetRequiredService<ERP.Infrastructure.Services.Marketplaces.MarketplaceNotaFiscalSyncBackgroundService>());

// MudBlazor Services
builder.Services.AddMudServices();

// API Controllers (para endpoints REST)
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Services do Blazor
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options => options.DetailedErrors = true);

// Autenticação no Blazor Server
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, ERP.Web.Services.CustomAuthStateProvider>();
builder.Services.AddScoped<ERP.Web.Services.CustomAuthStateProvider>(sp => (ERP.Web.Services.CustomAuthStateProvider)sp.GetRequiredService<AuthenticationStateProvider>());

var app = builder.Build();

var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost
};
forwardedHeadersOptions.KnownNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

// Seed automático do Banco de Dados no Startup
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<ApplicationDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();

        await DatabaseSeeder.SeedAsync(context, userManager, roleManager);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Ocorreu um erro ao popular o banco de dados inicial.");
    }
}

// Pipelines HTTP
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
else
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(ptBrCulture),
    SupportedCultures = [ptBrCulture],
    SupportedUICultures = [ptBrCulture]
});

app.UseStaticFiles();
app.UseAntiforgery();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
