namespace ERP.Application.Marketplaces;

/// <summary>
/// Notificador não-bloqueante para enfileirar sincronização de estoque de produtos
/// com os marketplaces conectados após alterações de saldo no ERP.
/// </summary>
public interface IMarketplaceEstoqueSyncNotifier
{
    void NotificarAlteracaoEstoque(int empresaId, params int[] produtoIds);
}
