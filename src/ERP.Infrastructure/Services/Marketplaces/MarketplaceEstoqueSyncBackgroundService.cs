using System.Threading.Channels;
using ERP.Application.Marketplaces;
using ERP.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ERP.Infrastructure.Services.Marketplaces;

/// <summary>
/// Fila em memória (Channel) + BackgroundService que processa sincronizações de estoque
/// para marketplaces sem bloquear vendas, PDV ou movimentações locais.
/// </summary>
public class MarketplaceEstoqueSyncBackgroundService : BackgroundService, IMarketplaceEstoqueSyncNotifier
{
    private readonly Channel<(int EmpresaId, int ProdutoId)> _channel =
        Channel.CreateUnbounded<(int, int)>(new UnboundedChannelOptions { SingleReader = true });

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MarketplaceEstoqueSyncBackgroundService> _logger;

    public MarketplaceEstoqueSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<MarketplaceEstoqueSyncBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public void NotificarAlteracaoEstoque(int empresaId, params int[] produtoIds)
    {
        if (empresaId <= 0 || produtoIds == null || produtoIds.Length == 0) return;

        foreach (var produtoId in produtoIds.Distinct())
        {
            if (produtoId > 0)
            {
                _channel.Writer.TryWrite((empresaId, produtoId));
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (empresaId, produtoId) in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                var possuiConfigAtiva = await db.EmpresaMarketplaceConfigs
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(c => c.EmpresaId == empresaId && c.Ativo, stoppingToken);

                if (!possuiConfigAtiva) continue;

                var integracao = scope.ServiceProvider.GetRequiredService<IMarketplaceIntegracaoService>();
                await integracao.SincronizarEstoqueProdutoAsync(empresaId, produtoId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Falha ao sincronizar estoque do produto {ProdutoId} (Empresa {EmpresaId}) nos marketplaces.",
                    produtoId, empresaId);
            }
        }
    }
}
