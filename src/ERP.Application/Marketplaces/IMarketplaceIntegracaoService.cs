using ERP.Application.Marketplaces.DTOs;
using ERP.Domain.Core.Entities.Marketplaces;
using ERP.Domain.Core.Enums;

namespace ERP.Application.Marketplaces;

public interface IMarketplaceIntegracaoService
{
    Task<EmpresaMarketplaceConfig?> ObterConfigEmpresaAsync(int empresaId, CancellationToken ct = default);
    Task<EmpresaMarketplaceConfig> ProvisionarTenantEmpresaAsync(int empresaId, CancellationToken ct = default);
    Task<EmpresaMarketplaceConfig> SalvarChaveManualAsync(int empresaId, string tenantId, string tenantName, string apiKey, bool syncAuto, CancellationToken ct = default);

    Task<List<string>> ListarCanaisSuportadosAsync(int empresaId, CancellationToken ct = default);
    Task<List<MarketplaceConnectionDto>> ListarConexoesAsync(int empresaId, CancellationToken ct = default);
    Task<StartOAuthResponseDto> IniciarOAuthAsync(int empresaId, string channel, string accountLabel, string redirectUri, Dictionary<string, object>? metadata = null, CancellationToken ct = default);
    Task<MarketplaceConnectionDto> ConcluirOAuthAsync(int empresaId, string connectionId, string code, string redirectUri, string? apiAddress = null, string? storeId = null, string? storeHost = null, CancellationToken ct = default);
    Task<MarketplaceConnectionDto> ConectarTrayManualAsync(int empresaId, string accountLabel, string storeUrl, string code, TrayConnectionSettingsDto? settings = null, CancellationToken ct = default);
    Task<MarketplaceConnectionDto> AtualizarConfigConexaoAsync(int empresaId, string connectionId, TrayConnectionSettingsDto settings, CancellationToken ct = default);
    Task<ConnectionTestResultDto> TestarConexaoAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task<MarketplaceConnectionDto> ForcarRefreshTokenAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task<List<TrayOrderStatusDto>> ListarStatusPedidoTrayAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task<List<DepositoOptionDto>> ListarDepositosEmpresaAsync(int empresaId, CancellationToken ct = default);
    Task ExcluirConexaoAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task<List<MarketplaceCategoryDto>> ListarCategoriasCanalAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task<SyncExistingMappingsResultDto> VincularProdutosExistentesAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task<ConnectionLogsResponseDto> ObterLogsConexaoAsync(int empresaId, string connectionId, int limit = 50, CancellationToken ct = default);

    Task<List<ProductMappingDto>> ListarMapeamentosAsync(int empresaId, string? connectionId = null, CancellationToken ct = default);
    Task PublicarOuAtualizarProdutoAsync(int empresaId, string connectionId, int produtoId, string? categoryId = null, CancellationToken ct = default);
    Task SincronizarEstoqueProdutoAsync(int empresaId, int produtoId, CancellationToken ct = default);

    Task<List<MarketplaceOrderDto>> ListarPedidosHubAsync(int empresaId, string? connectionId = null, CancellationToken ct = default);
    Task<ImportacaoPedidosResultadoDto> SincronizarEImportarPedidosAsync(int empresaId, string connectionId, DateTime? updatedSince = null, CancellationToken ct = default);
    Task<int> ImportarPedidoManualAsync(int empresaId, string connectionId, string externalOrderId, CancellationToken ct = default);
    Task ProcessarEventoPedidoWebhookAsync(string tenantId, string connectionId, string channel, string externalOrderId, MarketplaceOrderDto? order, CancellationToken ct = default);
    Task EnviarRastreioAsync(int empresaId, string connectionId, string externalOrderId, EnviarRastreioRequestDto request, CancellationToken ct = default);
    Task<EnviarNotaFiscalResultDto> EnviarNotaFiscalPedidoAsync(int empresaId, int notaFiscalId, bool forcarReenvio = false, CancellationToken ct = default);
    Task<EnviarNotaFiscalResultDto> EnviarNotaFiscalPorPedidoMarketplaceAsync(int empresaId, string connectionId, string externalOrderId, bool forcarReenvio = false, CancellationToken ct = default);
    Task<bool> CancelarPedidoMarketplaceNoErpAsync(int empresaId, int pedidoVendaId, string motivo, CancellationToken ct = default);
    Task AtualizarStatusExpedicaoLoteAsync(int empresaId, IReadOnlyList<int> pedidoVendaIds, StatusExpedicaoMarketplace novoStatus, CancellationToken ct = default);
    Task RegistrarImpressaoPickingAsync(int empresaId, IReadOnlyList<int> pedidoVendaIds, CancellationToken ct = default);
    Task RegistrarImpressaoDanfeAsync(int empresaId, IReadOnlyList<int> pedidoVendaIds, CancellationToken ct = default);
}
