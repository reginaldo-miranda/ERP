using System.Security.Cryptography;
using System.Text;
using ERP.Application.Marketplaces;
using ERP.Application.Marketplaces.DTOs;
using ERP.Infrastructure.Services.Marketplaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ERP.Web.Controllers;

/// <summary>
/// Endpoint interno chamado pela api_integracoes após receber e processar um webhook
/// de pedido de marketplace (ex.: Tray), protegido por X-Admin-Key.
/// </summary>
[ApiController]
[Route("api/internal/marketplaces")]
[AllowAnonymous]
public class MarketplacesWebhookController : ControllerBase
{
    private readonly IMarketplaceIntegracaoService _marketplaceService;
    private readonly ApiIntegracoesOptions _options;
    private readonly ILogger<MarketplacesWebhookController> _logger;

    public MarketplacesWebhookController(
        IMarketplaceIntegracaoService marketplaceService,
        IOptions<ApiIntegracoesOptions> options,
        ILogger<MarketplacesWebhookController> logger)
    {
        _marketplaceService = marketplaceService;
        _options = options.Value;
        _logger = logger;
    }

    [HttpPost("order-event")]
    public async Task<IActionResult> HandleOrderEvent([FromBody] MarketplaceOrderWebhookEventDto payload, CancellationToken ct)
    {
        var expectedKey = _options.AdminApiKey?.Trim() ?? string.Empty;
        var providedKey = Request.Headers["X-Admin-Key"].FirstOrDefault()?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(expectedKey) || !SecureEquals(expectedKey, providedKey))
        {
            return Unauthorized(new { message = "X-Admin-Key inválida ou ausente." });
        }

        if (payload == null || string.IsNullOrWhiteSpace(payload.TenantId) || string.IsNullOrWhiteSpace(payload.ConnectionId) || string.IsNullOrWhiteSpace(payload.ExternalOrderId))
        {
            return BadRequest(new { message = "Payload de evento de pedido incompleto." });
        }

        try
        {
            await _marketplaceService.ProcessarEventoPedidoWebhookAsync(
                payload.TenantId,
                payload.ConnectionId,
                payload.Channel,
                payload.ExternalOrderId,
                payload.Order,
                ct);

            return Ok(new { ok = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Erro ao processar evento interno de pedido marketplace {ExternalOrderId} ({Channel}/{ConnectionId}).",
                payload.ExternalOrderId, payload.Channel, payload.ConnectionId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { ok = false, message = ex.Message });
        }
    }

    private static bool SecureEquals(string a, string b)
    {
        var bytesA = Encoding.UTF8.GetBytes(a);
        var bytesB = Encoding.UTF8.GetBytes(b);
        return bytesA.Length == bytesB.Length && CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }
}
