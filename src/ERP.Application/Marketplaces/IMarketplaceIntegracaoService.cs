using ERP.Application.Marketplaces.DTOs;
using ERP.Domain.Core.Entities.Marketplaces;

namespace ERP.Application.Marketplaces;

public interface IMarketplaceIntegracaoService
{
    Task<EmpresaMarketplaceConfig?> ObterConfigEmpresaAsync(int empresaId, CancellationToken ct = default);
    Task<EmpresaMarketplaceConfig> ProvisionarTenantEmpresaAsync(int empresaId, CancellationToken ct = default);
    Task<EmpresaMarketplaceConfig> SalvarChaveManualAsync(int empresaId, string tenantId, string tenantName, string apiKey, bool syncAuto, CancellationToken ct = default);

    Task<List<string>> ListarCanaisSuportadosAsync(int empresaId, CancellationToken ct = default);
    Task<List<MarketplaceConnectionDto>> ListarConexoesAsync(int empresaId, CancellationToken ct = default);
    Task<StartOAuthResponseDto> IniciarOAuthAsync(int empresaId, string channel, string accountLabel, string redirectUri, CancellationToken ct = default);
    Task<MarketplaceConnectionDto> ConcluirOAuthAsync(int empresaId, string connectionId, string code, string redirectUri, CancellationToken ct = default);

    Task<List<ProductMappingDto>> ListarMapeamentosAsync(int empresaId, string? connectionId = null, CancellationToken ct = default);
    Task PublicarOuAtualizarProdutoAsync(int empresaId, string connectionId, int produtoId, string? categoryId = null, CancellationToken ct = default);
    Task SincronizarEstoqueProdutoAsync(int empresaId, int produtoId, CancellationToken ct = default);

    Task<List<MarketplaceOrderDto>> ListarPedidosHubAsync(int empresaId, string? connectionId = null, CancellationToken ct = default);
    Task<ImportacaoPedidosResultadoDto> SincronizarEImportarPedidosAsync(int empresaId, string connectionId, CancellationToken ct = default);
    Task EnviarRastreioAsync(int empresaId, string connectionId, string externalOrderId, string trackingCode, string? carrier = null, CancellationToken ct = default);
}
