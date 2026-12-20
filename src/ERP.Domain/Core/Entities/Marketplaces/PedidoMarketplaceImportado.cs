using ERP.Domain.Common;
using ERP.Domain.Core.Entities.Fiscal;
using ERP.Domain.Core.Entities.Vendas;
using ERP.Domain.Core.Enums;

namespace ERP.Domain.Core.Entities.Marketplaces;

/// <summary>
/// Registro de vínculo para evitar importação duplicada de pedidos do marketplace no módulo de Vendas
/// e acompanhar o status operacional de NF-e, rastreio, expedição e alertas.
/// </summary>
public class PedidoMarketplaceImportado : BaseEmpresaEntity
{
    public string ConnectionId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string ExternalOrderId { get; set; } = string.Empty;
    public int PedidoVendaId { get; set; }
    public PedidoVenda? PedidoVenda { get; set; }
    public DateTime ImportadoEm { get; set; } = DateTime.UtcNow;

    public string? StatusCanal { get; set; }
    public int? NotaFiscalId { get; set; }
    public NotaFiscal? NotaFiscal { get; set; }
    public string? ExternalInvoiceId { get; set; }
    public DateTime? NotaFiscalEnviadaEm { get; set; }
    public string? ErroEnvioNotaFiscal { get; set; }

    public string? CodigoRastreio { get; set; }
    public string? Transportadora { get; set; }
    public string? UrlRastreio { get; set; }
    public DateTime? DataEnvioRastreio { get; set; }

    public StatusExpedicaoMarketplace StatusExpedicao { get; set; } = StatusExpedicaoMarketplace.Pendente;
    public DateTime? PickingImpressoEm { get; set; }
    public DateTime? DanfeImpressaEm { get; set; }
    public DateTime? DespachadoEm { get; set; }

    public bool PossuiItensSemVinculo { get; set; }
    public bool AlertaCancelamentoPendente { get; set; }
    public string? MotivoAlerta { get; set; }
}
