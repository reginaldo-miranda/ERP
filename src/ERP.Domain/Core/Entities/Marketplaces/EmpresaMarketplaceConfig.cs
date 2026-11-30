using ERP.Domain.Common;

namespace ERP.Domain.Core.Entities.Marketplaces;

/// <summary>
/// Configuração de integração da Empresa com a api_integracoes (1 Tenant por Empresa).
/// </summary>
public class EmpresaMarketplaceConfig : BaseEmpresaEntity, IAggregateRoot
{
    public string TenantId { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public bool SincronizarPedidosAuto { get; set; } = true;
    public DateTime? UltimaSincronizacaoPedidos { get; set; }
}
