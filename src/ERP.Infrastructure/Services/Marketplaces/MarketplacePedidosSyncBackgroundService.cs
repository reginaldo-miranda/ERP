using ERP.Application.Marketplaces;
using ERP.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ERP.Infrastructure.Services.Marketplaces;

/// <summary>
/// Job periódico incremental (rede de segurança de 15 min) que sincroniza pedidos
/// das conexões ativas na api_integracoes para o módulo de Vendas do ERP.
/// </summary>
public class MarketplacePedidosSyncBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MarketplacePedidosSyncBackgroundService> _logger;

    public MarketplacePedidosSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<MarketplacePedidosSyncBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ExecutarSincronizacaoAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Erro no ciclo periódico de sincronização de pedidos de marketplace.");
            }

            await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
        }
    }

    private async Task ExecutarSincronizacaoAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var integracao = scope.ServiceProvider.GetRequiredService<IMarketplaceIntegracaoService>();

        var empresas = await context.EmpresaMarketplaceConfigs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Ativo && c.SincronizarPedidosAuto)
            .Select(c => new { c.EmpresaId, c.UltimaSincronizacaoPedidos })
            .ToListAsync(ct);

        foreach (var emp in empresas)
        {
            try
            {
                var updatedSince = emp.UltimaSincronizacaoPedidos?.AddMinutes(-15);
                var conexoes = await integracao.ListarConexoesAsync(emp.EmpresaId, ct);
                foreach (var conn in conexoes.Where(c => c.Status == "CONNECTED"))
                {
                    await integracao.SincronizarEImportarPedidosAsync(emp.EmpresaId, conn.Id, updatedSince, ct);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha ao sincronizar pedidos da empresa {EmpresaId}.", emp.EmpresaId);
            }
        }
    }
}
