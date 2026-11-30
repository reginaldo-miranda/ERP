using ERP.Domain.Common;
using ERP.Domain.Core.Entities.Vendas;

namespace ERP.Domain.Core.Entities.Marketplaces;

/// <summary>
/// Registro de vínculo para evitar importação duplicada de pedidos do marketplace no módulo de Vendas.
/// </summary>
public class PedidoMarketplaceImportado : BaseEmpresaEntity
{
    public string ConnectionId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string ExternalOrderId { get; set; } = string.Empty;
    public int PedidoVendaId { get; set; }
    public PedidoVenda? PedidoVenda { get; set; }
    public DateTime ImportadoEm { get; set; } = DateTime.UtcNow;
}
