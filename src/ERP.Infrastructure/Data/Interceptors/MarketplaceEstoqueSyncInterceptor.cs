using System.Runtime.CompilerServices;
using ERP.Application.Marketplaces;
using ERP.Domain.Core.Entities.Cadastros;
using ERP.Domain.Core.Entities.Estoque;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ERP.Infrastructure.Data.Interceptors;

/// <summary>
/// Intercepta alterações em EstoqueProduto após SaveChanges bem-sucedido e notifica
/// o background worker de sincronização com marketplaces de forma não-bloqueante.
/// </summary>
public class MarketplaceEstoqueSyncInterceptor : SaveChangesInterceptor
{
    private readonly IMarketplaceEstoqueSyncNotifier _notifier;
    private readonly ConditionalWeakTable<DbContext, List<(int EmpresaId, int ProdutoId)>> _pendentes = new();

    public MarketplaceEstoqueSyncInterceptor(IMarketplaceEstoqueSyncNotifier notifier)
    {
        _notifier = notifier;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CapturarAlteracoes(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        CapturarAlteracoes(eventData.Context);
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

    private void CapturarAlteracoes(DbContext? context)
    {
        if (context == null) return;

        var itens = context.ChangeTracker.Entries<EstoqueProduto>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => (e.Entity.EmpresaId, e.Entity.ProdutoId))
            .Where(x => x.EmpresaId > 0 && x.ProdutoId > 0)
            .ToList();

        var precoAlterado = context.ChangeTracker.Entries<Produto>()
            .Where(e => e.State == EntityState.Modified)
            .Where(e =>
            {
                var prop = e.Property(p => p.PrecoVenda);
                return prop.IsModified && !Equals(prop.OriginalValue, prop.CurrentValue);
            })
            .Select(e => (e.Entity.EmpresaId, e.Entity.Id))
            .Where(x => x.EmpresaId > 0 && x.Id > 0);

        itens.AddRange(precoAlterado);
        itens = itens.Distinct().ToList();

        if (itens.Count == 0)
        {
            _pendentes.Remove(context);
            return;
        }

        _pendentes.AddOrUpdate(context, itens);
    }

    private void DispararNotificacoes(DbContext? context)
    {
        if (context == null) return;
        if (!_pendentes.TryGetValue(context, out var itens)) return;
        _pendentes.Remove(context);

        foreach (var grupo in itens.GroupBy(x => x.EmpresaId))
        {
            _notifier.NotificarAlteracaoEstoque(grupo.Key, grupo.Select(g => g.ProdutoId).ToArray());
        }
    }
}
