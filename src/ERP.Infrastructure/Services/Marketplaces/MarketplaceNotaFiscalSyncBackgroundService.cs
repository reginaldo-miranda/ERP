using System.Threading.Channels;
using ERP.Application.Marketplaces;
using ERP.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ERP.Infrastructure.Services.Marketplaces;

/// <summary>
/// Fila em memória (Channel) + BackgroundService que envia automaticamente NF-e autorizadas
/// para os pedidos de marketplace correspondentes, sem bloquear a autorização fiscal.
/// </summary>
public class MarketplaceNotaFiscalSyncBackgroundService : BackgroundService, IMarketplaceNotaFiscalSyncNotifier
{
    private readonly Channel<(int EmpresaId, int NotaFiscalId)> _channel =
        Channel.CreateUnbounded<(int, int)>(new UnboundedChannelOptions { SingleReader = true });

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MarketplaceNotaFiscalSyncBackgroundService> _logger;

    public MarketplaceNotaFiscalSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<MarketplaceNotaFiscalSyncBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public void NotificarNotaFiscalAutorizada(int empresaId, params int[] notaFiscalIds)
    {
        if (empresaId <= 0 || notaFiscalIds == null || notaFiscalIds.Length == 0) return;

        foreach (var notaFiscalId in notaFiscalIds.Distinct())
        {
            if (notaFiscalId > 0)
            {
                _channel.Writer.TryWrite((empresaId, notaFiscalId));
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (empresaId, notaFiscalId) in _channel.Reader.ReadAllAsync(stoppingToken))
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

                var notaPedidoId = await db.NotasFiscais
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(n => n.Id == notaFiscalId && n.EmpresaId == empresaId)
                    .Select(n => n.PedidoVendaId)
                    .FirstOrDefaultAsync(stoppingToken);

                if (!notaPedidoId.HasValue) continue;

                var ehPedidoMarketplace = await db.PedidosMarketplaceImportados
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(p => p.EmpresaId == empresaId && p.PedidoVendaId == notaPedidoId.Value, stoppingToken);

                if (!ehPedidoMarketplace) continue;

                var integracao = scope.ServiceProvider.GetRequiredService<IMarketplaceIntegracaoService>();
                var res = await integracao.EnviarNotaFiscalPedidoAsync(empresaId, notaFiscalId, forcarReenvio: false, stoppingToken);
                if (!res.Sucesso)
                {
                    _logger.LogWarning(
                        "Envio automático de NF-e {NotaFiscalId} (Empresa {EmpresaId}) para marketplace não concluído: {Mensagem}",
                        notaFiscalId, empresaId, res.Mensagem);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Falha ao enviar NF-e {NotaFiscalId} (Empresa {EmpresaId}) para o marketplace.",
                    notaFiscalId, empresaId);
            }
        }
    }
}
