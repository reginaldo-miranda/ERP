namespace ERP.Application.Marketplaces;

/// <summary>
/// Notificador não-bloqueante para enfileirar envio de NF-e autorizada
/// aos marketplaces conectados (ex.: Tray POST /orders/:id/invoices).
/// </summary>
public interface IMarketplaceNotaFiscalSyncNotifier
{
    void NotificarNotaFiscalAutorizada(int empresaId, params int[] notaFiscalIds);
}
