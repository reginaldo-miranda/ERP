using ERP.Application.Fiscal.Common;
using ERP.Domain.Core.Enums;
using ERP.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ERP.Infrastructure.Services.Fiscal;

/// <summary>
/// Worker em background que retenta periodicamente a autorização na SEFAZ
/// de notas fiscais (NFC-e) emitidas em contingência offline.
/// </summary>
public class ContingenciaNfeWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ContingenciaNfeWorker> _logger;

    public ContingenciaNfeWorker(IServiceScopeFactory scopeFactory, ILogger<ContingenciaNfeWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var fiscalService = scope.ServiceProvider.GetRequiredService<IFiscalService>();

                var pendentes = await db.NotasFiscais
                    .IgnoreQueryFilters()
                    .Where(n => n.Status == StatusNotaFiscal.Assinada
                                && n.TipoEmissao == TipoEmissaoFiscal.ContingenciaOfflineNFCe
                                && !string.IsNullOrEmpty(n.ChaveAcesso))
                    .OrderBy(n => n.DataEmissao)
                    .Take(20)
                    .ToListAsync(stoppingToken);

                foreach (var nf in pendentes)
                {
                    try
                    {
                        var res = await fiscalService.RetentarContingenciaAsync(nf, stoppingToken);
                        if (res.Autorizada)
                        {
                            _logger.LogInformation("Nota {Chave} em contingência autorizada automaticamente.", nf.ChaveAcesso);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Erro ao retentar contingência da nota {NotaId}.", nf.Id);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro no ciclo do ContingenciaNfeWorker.");
            }

            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
    }
}
