using System.Runtime.CompilerServices;
using ERP.Application.Marketplaces;
using ERP.Domain.Core.Entities.Fiscal;
using ERP.Domain.Core.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ERP.Infrastructure.Data.Interceptors;

/// <summary>
/// Intercepta transições de NotaFiscal (modelo NF-e) para StatusNotaFiscal.Autorizada
/// após SaveChanges bem-sucedido e notifica o worker de envio ao marketplace.
/// </summary>
public class MarketplaceNotaFiscalSyncInterceptor : SaveChangesInterceptor
{
    private readonly IMarketplaceNotaFiscalSyncNotifier _notifier;
    private readonly ConditionalWeakTable<DbContext, List<NotaFiscal>> _pendentes = new();

    public MarketplaceNotaFiscalSyncInterceptor(IMarketplaceNotaFiscalSyncNotifier notifier)
    {
        _notifier = notifier;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CapturarAutorizacoes(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        CapturarAutorizacoes(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        DispararNotificacoes(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        DispararNotificacoes(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context != null) _pendentes.Remove(eventData.Context);
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context != null) _pendentes.Remove(eventData.Context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void CapturarAutorizacoes(DbContext? context)
    {
        if (context == null) return;

        var autorizadas = new List<NotaFiscal>();
        foreach (var entry in context.ChangeTracker.Entries<NotaFiscal>())
        {
            if (entry.Entity.Modelo != ModeloDocumentoFiscal.NFe) continue;
            if (!entry.Entity.PedidoVendaId.HasValue || entry.Entity.PedidoVendaId.Value <= 0) continue;
            if (entry.Entity.Status != StatusNotaFiscal.Autorizada) continue;

            if (entry.State == EntityState.Added)
            {
                autorizadas.Add(entry.Entity);
            }
            else if (entry.State == EntityState.Modified)
            {
                var statusProp = entry.Property(n => n.Status);
                if (statusProp.IsModified && statusProp.OriginalValue != StatusNotaFiscal.Autorizada)
                {
                    autorizadas.Add(entry.Entity);
                }
            }
        }

        if (autorizadas.Count == 0)
        {
            _pendentes.Remove(context);
            return;
        }

        _pendentes.AddOrUpdate(context, autorizadas);
    }

    private void DispararNotificacoes(DbContext? context)
    {
        if (context == null) return;
        if (!_pendentes.TryGetValue(context, out var notas)) return;
        _pendentes.Remove(context);

        foreach (var grupo in notas.Where(n => n.EmpresaId > 0 && n.Id > 0).GroupBy(n => n.EmpresaId))
        {
            _notifier.NotificarNotaFiscalAutorizada(grupo.Key, grupo.Select(n => n.Id).ToArray());
        }
    }
}
