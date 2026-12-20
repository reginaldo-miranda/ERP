using System.Text.Json.Serialization;
using ERP.Application.Fiscal.DTOs;
using ERP.Domain.Core.Enums;

namespace ERP.Application.Marketplaces.DTOs;

public class MarketplaceTenantDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ApiKey { get; set; }
    public string? ApiKeyPrefix { get; set; }
    public bool Active { get; set; }
}

public class MarketplaceChannelsResponse
{
    public List<string> Channels { get; set; } = new();
}

public class MarketplaceConnectionDto
{
    public string Id { get; set; } = string.Empty;
    public string TenantId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string AccountLabel { get; set; } = string.Empty;
    public string? ExternalSellerId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? TokenExpiresAt { get; set; }
    public DateTime? RefreshTokenExpiresAt { get; set; }
    public string? LastError { get; set; }
    public Dictionary<string, System.Text.Json.JsonElement>? Metadata { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class StartOAuthRequestDto
{
    public string Channel { get; set; } = string.Empty;
    public string AccountLabel { get; set; } = string.Empty;
    public string RedirectUri { get; set; } = string.Empty;
    public Dictionary<string, object>? Metadata { get; set; }
}

public class StartOAuthResponseDto
{
    public string ConnectionId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string AuthorizationUrl { get; set; } = string.Empty;
}

public class OAuthCallbackRequestDto
{
    public string Code { get; set; } = string.Empty;
    public string RedirectUri { get; set; } = string.Empty;
    public string? ApiAddress { get; set; }
    public string? StoreId { get; set; }
    public string? StoreHost { get; set; }
}

public class ConnectTrayManualRequestDto
{
    public string AccountLabel { get; set; } = string.Empty;
    public string StoreUrl { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public Dictionary<string, object>? Settings { get; set; }
}

public class TrayConnectionSettingsDto
{
    public string? AccountLabel { get; set; }
    public int? DepositoId { get; set; }
    public int? MargemSeguranca { get; set; }
    public string? TrayEnviadoStatusId { get; set; }
    public List<string>? TrayStatusPagos { get; set; }
    public string? SkuPrefix { get; set; }
    public string? StoreUrl { get; set; }
    public int? DefaultWeightGrams { get; set; }
    public int? DefaultHeightCm { get; set; }
    public int? DefaultWidthCm { get; set; }
    public int? DefaultLengthCm { get; set; }
    public string? DefaultCategoryId { get; set; }
    public Dictionary<string, string>? CategoryMappings { get; set; }
}

public class TrayRateLimitSnapshotDto
{
    public int MinuteUsed { get; set; }
    public int MinuteLimit { get; set; }
    public int DayUsed { get; set; }
    public int DayLimit { get; set; }
}

public class ConnectionTestResultDto
{
    public bool Ok { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string ConnectionId { get; set; } = string.Empty;
    public string? ExternalSellerId { get; set; }
    public string? StoreName { get; set; }
    public string? StoreUrl { get; set; }
    public string? InternalStatus { get; set; }
    public string? ApiAddress { get; set; }
    public DateTime? TokenExpiresAt { get; set; }
    public DateTime? RefreshTokenExpiresAt { get; set; }
    public TrayRateLimitSnapshotDto? RateLimit { get; set; }
}

public class TrayOrderStatusDto
{
    public string Id { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool ShowBackoffice { get; set; }
}

public class DepositoOptionDto
{
    public int Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public bool Padrao { get; set; }
}

public class ProductMappingDto
{
    public string Id { get; set; } = string.Empty;
    public string ConnectionId { get; set; } = string.Empty;
    public string LocalSku { get; set; } = string.Empty;
    public string ExternalItemId { get; set; } = string.Empty;
    public string ExternalVariationId { get; set; } = string.Empty;
    public DateTime? LastSyncedAt { get; set; }
}

public class UpsertMarketplaceProductRequestDto
{
    public string LocalSku { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public decimal Stock { get; set; }
    public List<string>? Images { get; set; }
    public string? CategoryId { get; set; }
    public Dictionary<string, object>? Attributes { get; set; }
    public Dictionary<string, object>? ChannelOverrides { get; set; }
}

public class MarketplaceCategoryDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string? ParentId { get; set; }
}

public class SyncExistingMappingsResultDto
{
    public int Scanned { get; set; }
    public int WithReference { get; set; }
    public int Linked { get; set; }
    public int AlreadyMapped { get; set; }
    public int SkippedByPrefix { get; set; }
}

public class SyncJobLogDto
{
    public string Id { get; set; } = string.Empty;
    public string? ConnectionId { get; set; }
    public string Domain { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class TrayApiLogDto
{
    public string Id { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public int DurationMs { get; set; }
    public string? ResponseSummary { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ConnectionLogsResponseDto
{
    public List<SyncJobLogDto> SyncJobs { get; set; } = new();
    public List<TrayApiLogDto> TrayApiLogs { get; set; } = new();
}

public class UpdateMarketplaceInventoryRequestDto
{
    public string LocalSku { get; set; } = string.Empty;
    public string ExternalItemId { get; set; } = string.Empty;
    public string? ExternalVariationId { get; set; }
    public decimal? Stock { get; set; }
    public decimal? Price { get; set; }
}

public class MarketplaceOrderAddressDto
{
    public string? Street { get; set; }
    public string? Number { get; set; }
    public string? Complement { get; set; }
    public string? Neighborhood { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? ZipCode { get; set; }
}

public class MarketplaceOrderBuyerDto
{
    public string? Name { get; set; }
    public string? CompanyName { get; set; }
    public string? Email { get; set; }
    public string? Document { get; set; }
    public string? Ie { get; set; }
    public string? Phone { get; set; }
    public MarketplaceOrderAddressDto? Address { get; set; }
}

public class MarketplaceOrderItemDto
{
    public string? LocalSku { get; set; }
    public string? Sku { get; set; }
    public string? ExternalItemId { get; set; }
    public string? ExternalVariationId { get; set; }
    public string? Title { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public class MarketplaceOrderInvoiceInfoDto
{
    public string? ExternalInvoiceId { get; set; }
    public string? Number { get; set; }
    public string? Serie { get; set; }
    public string? Key { get; set; }
    public string? IssueDate { get; set; }
    public decimal? Value { get; set; }
    public string? Link { get; set; }
}

public class MarketplaceOrderShippingDto
{
    public string? TrackingCode { get; set; }
    public string? Carrier { get; set; }
    public string? SendingDate { get; set; }
    public string? TrackingUrl { get; set; }
    public string? ShippingMethod { get; set; }
    public string? LabelUrl { get; set; }
    public decimal? ShippingAmount { get; set; }
    public decimal? DiscountAmount { get; set; }
    public decimal? SubtotalAmount { get; set; }
    public string? PaymentMethod { get; set; }
    public List<MarketplaceOrderInvoiceInfoDto>? Invoices { get; set; }
}

public class MarketplaceOrderDto
{
    public string Id { get; set; } = string.Empty;
    public string ConnectionId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string ExternalOrderId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "BRL";
    public MarketplaceOrderBuyerDto? BuyerData { get; set; }
    public List<MarketplaceOrderItemDto> Items { get; set; } = new();
    public MarketplaceOrderShippingDto? ShippingData { get; set; }
    public DateTime PlacedAt { get; set; }

    // Campos derivados / enriquecidos pelo ERP
    public decimal ValorFrete { get; set; }
    public decimal ValorDesconto { get; set; }
    public decimal SubtotalProdutos { get; set; }
    public bool ElegivelImportacaoAutomatica { get; set; }
    public bool JaImportadoNoErp { get; set; }
    public int? PedidoVendaId { get; set; }
    public string? PedidoVendaNumero { get; set; }
    public string? PedidoVendaStatus { get; set; }

    public int? NotaFiscalId { get; set; }
    public int? NotaFiscalNumero { get; set; }
    public int? NotaFiscalSerie { get; set; }
    public string? NotaFiscalChave { get; set; }
    public string? NotaFiscalStatus { get; set; }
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

public class EnviarRastreioRequestDto
{
    public string TrackingCode { get; set; } = string.Empty;
    public string? Carrier { get; set; }
    public string? SendingDate { get; set; }
    public string? TrackingUrl { get; set; }
    public bool MarkAsShipped { get; set; } = true;
}

public class SendOrderInvoiceRequestDto
{
    public string Number { get; set; } = string.Empty;
    public string Serie { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public string IssueDate { get; set; } = string.Empty;
    public string? Link { get; set; }
}

public class SendOrderInvoiceApiResponseDto
{
    public bool Sent { get; set; }
    public string? ExternalOrderId { get; set; }
    public string? ExternalInvoiceId { get; set; }
}

public class EnviarNotaFiscalResultDto
{
    public bool Sucesso { get; set; }
    public string Mensagem { get; set; } = string.Empty;
    public string? ExternalInvoiceId { get; set; }
}

public class MarketplaceOrderWebhookEventDto
{
    public string TenantId { get; set; } = string.Empty;
    public string ConnectionId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string ExternalOrderId { get; set; } = string.Empty;
    public MarketplaceOrderDto? Order { get; set; }
}

public class SyncOrdersResponseDto
{
    public int SyncedCount { get; set; }
    public List<MarketplaceOrderDto> Orders { get; set; } = new();
}

public class ImportacaoPedidosResultadoDto
{
    public int SincronizadosDaApi { get; set; }
    public int ImportadosNoErp { get; set; }
    public int IgnoradosDuplicados { get; set; }
    public int IgnoradosPorStatus { get; set; }
    public int CanceladosAutomaticamente { get; set; }
    public int AlertasCancelamento { get; set; }
}

public class ItemResultadoLoteNfeDto
{
    public string ExternalOrderId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public int? PedidoVendaId { get; set; }
    public string? PedidoVendaNumero { get; set; }
    public string? ClienteNome { get; set; }
    public string Situacao { get; set; } = string.Empty; // "Autorizada", "Ignorado", "Erro"
    public string Mensagem { get; set; } = string.Empty;
    public int? NotaFiscalId { get; set; }
    public string? CodigoErro { get; set; }
    public int? ClienteId { get; set; }
    public List<CampoFaltanteFiscalDto> CamposFaltantes { get; set; } = new();
}
