using System.Text.Json.Serialization;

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
}

public class UpdateMarketplaceInventoryRequestDto
{
    public string LocalSku { get; set; } = string.Empty;
    public string ExternalItemId { get; set; } = string.Empty;
    public string? ExternalVariationId { get; set; }
    public decimal? Stock { get; set; }
    public decimal? Price { get; set; }
}

public class MarketplaceOrderBuyerDto
{
    public string? Name { get; set; }
    public string? Email { get; set; }
    public string? Document { get; set; }
    public string? Phone { get; set; }
}

public class MarketplaceOrderItemDto
{
    public string? LocalSku { get; set; }
    public string? Sku { get; set; }
    public string? Title { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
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
    public DateTime PlacedAt { get; set; }
    public bool JaImportadoNoErp { get; set; }
    public int? PedidoVendaId { get; set; }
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
}
