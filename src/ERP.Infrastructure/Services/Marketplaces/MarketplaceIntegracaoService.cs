using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ERP.Application.Marketplaces;
using ERP.Application.Marketplaces.DTOs;
using ERP.Domain.Core.Entities.Cadastros;
using ERP.Domain.Core.Entities.Estoque;
using ERP.Domain.Core.Entities.Financeiro;
using ERP.Domain.Core.Entities.Marketplaces;
using ERP.Domain.Core.Entities.Vendas;
using ERP.Domain.Core.Enums;
using ERP.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Infrastructure.Services.Marketplaces;

/// <summary>
/// Serviço responsável pela comunicação com a api_integracoes (NestJS) e
/// sincronização isolada de conexões OAuth2, catálogo, estoque e pedidos.
/// </summary>
public class MarketplaceIntegracaoService : IMarketplaceIntegracaoService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private static readonly JsonSerializerOptions IgnoreNullJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly ApplicationDbContext _context;
    private readonly ApiIntegracoesOptions _options;
    private readonly ILogger<MarketplaceIntegracaoService> _logger;

    public MarketplaceIntegracaoService(
        HttpClient http,
        ApplicationDbContext context,
        IOptions<ApiIntegracoesOptions> options,
        ILogger<MarketplaceIntegracaoService> logger)
    {
        _http = http;
        _context = context;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<EmpresaMarketplaceConfig?> ObterConfigEmpresaAsync(int empresaId, CancellationToken ct = default)
    {
        return await _context.EmpresaMarketplaceConfigs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Ativo, ct);
    }

    public async Task<EmpresaMarketplaceConfig> ProvisionarTenantEmpresaAsync(int empresaId, CancellationToken ct = default)
    {
        var existente = await _context.EmpresaMarketplaceConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId, ct);

        if (existente != null && !string.IsNullOrWhiteSpace(existente.ApiKey))
        {
            existente.Ativo = true;
            await _context.SaveChangesAsync(ct);
            return existente;
        }

        var empresa = await _context.Empresas
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == empresaId, ct)
            ?? throw new InvalidOperationException($"Empresa {empresaId} não encontrada.");

        var tenantName = string.IsNullOrWhiteSpace(empresa.NomeFantasia) ? empresa.RazaoSocial : empresa.NomeFantasia;

        using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/tenants");
        req.Headers.Add("X-Admin-Key", _options.AdminApiKey);
        req.Content = JsonContent.Create(new { name = $"{tenantName} (ERP #{empresa.Id})" });

        var resp = await _http.SendAsync(req, ct);
        await GarantirSucessoAsync(resp, "Provisionar tenant na api_integracoes", ct);

        var created = await resp.Content.ReadFromJsonAsync<MarketplaceTenantDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida ao criar tenant na api_integracoes.");

        if (string.IsNullOrWhiteSpace(created.ApiKey))
            throw new InvalidOperationException("A api_integracoes não retornou a ApiKey do tenant.");

        return await SalvarChaveManualAsync(empresaId, created.Id, created.Name, created.ApiKey, true, ct);
    }

    public async Task<EmpresaMarketplaceConfig> SalvarChaveManualAsync(
        int empresaId,
        string tenantId,
        string tenantName,
        string apiKey,
        bool syncAuto,
        CancellationToken ct = default)
    {
        var config = await _context.EmpresaMarketplaceConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId, ct);

        if (config == null)
        {
            config = new EmpresaMarketplaceConfig
            {
                EmpresaId = empresaId,
                TenantId = tenantId,
                TenantName = tenantName,
                ApiKey = apiKey,
                SincronizarPedidosAuto = syncAuto,
                Ativo = true
            };
            _context.EmpresaMarketplaceConfigs.Add(config);
        }
        else
        {
            config.TenantId = tenantId;
            config.TenantName = tenantName;
            config.ApiKey = apiKey;
            config.SincronizarPedidosAuto = syncAuto;
            config.Ativo = true;
        }

        await _context.SaveChangesAsync(ct);
        return config;
    }

    public async Task<List<string>> ListarCanaisSuportadosAsync(int empresaId, CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(empresaId, HttpMethod.Get, "/connections/channels", null, ct);
        await GarantirSucessoAsync(resp, "Listar canais suportados", ct);

        var payload = await resp.Content.ReadFromJsonAsync<MarketplaceChannelsResponse>(JsonOptions, ct);
        return payload?.Channels ?? new List<string>();
    }

    public async Task<List<MarketplaceConnectionDto>> ListarConexoesAsync(int empresaId, CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(empresaId, HttpMethod.Get, "/connections", null, ct);
        await GarantirSucessoAsync(resp, "Listar conexões de marketplace", ct);

        return await resp.Content.ReadFromJsonAsync<List<MarketplaceConnectionDto>>(JsonOptions, ct)
            ?? new List<MarketplaceConnectionDto>();
    }

    public async Task<StartOAuthResponseDto> IniciarOAuthAsync(
        int empresaId,
        string channel,
        string accountLabel,
        string redirectUri,
        Dictionary<string, object>? metadata = null,
        CancellationToken ct = default)
    {
        var body = new StartOAuthRequestDto
        {
            Channel = channel,
            AccountLabel = accountLabel,
            RedirectUri = redirectUri,
            Metadata = metadata
        };

        var resp = await SendTenantRequestAsync(empresaId, HttpMethod.Post, "/connections/oauth/start", body, ct);
        await GarantirSucessoAsync(resp, "Iniciar OAuth2 do marketplace", ct);

        return await resp.Content.ReadFromJsonAsync<StartOAuthResponseDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida ao iniciar OAuth2.");
    }

    public async Task<MarketplaceConnectionDto> ConcluirOAuthAsync(
        int empresaId,
        string connectionId,
        string code,
        string redirectUri,
        string? apiAddress = null,
        string? storeId = null,
        string? storeHost = null,
        CancellationToken ct = default)
    {
        var body = new OAuthCallbackRequestDto
        {
            Code = code,
            RedirectUri = redirectUri,
            ApiAddress = apiAddress,
            StoreId = storeId,
            StoreHost = storeHost
        };

        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/connections/{Uri.EscapeDataString(connectionId)}/oauth/callback",
            body,
            ct);

        await GarantirSucessoAsync(resp, "Concluir callback OAuth2", ct);

        return await resp.Content.ReadFromJsonAsync<MarketplaceConnectionDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida no callback OAuth2.");
    }

    public async Task<MarketplaceConnectionDto> ConectarTrayManualAsync(
        int empresaId,
        string accountLabel,
        string storeUrl,
        string code,
        TrayConnectionSettingsDto? settings = null,
        CancellationToken ct = default)
    {
        Dictionary<string, object>? settingsMap = null;
        if (settings != null)
        {
            settingsMap = new Dictionary<string, object>();
            if (settings.DepositoId.HasValue) settingsMap["depositoId"] = settings.DepositoId.Value;
            if (settings.MargemSeguranca.HasValue) settingsMap["margemSeguranca"] = settings.MargemSeguranca.Value;
            if (!string.IsNullOrWhiteSpace(settings.TrayEnviadoStatusId)) settingsMap["trayEnviadoStatusId"] = settings.TrayEnviadoStatusId;
            if (settings.TrayStatusPagos != null) settingsMap["trayStatusPagos"] = settings.TrayStatusPagos;
            if (!string.IsNullOrWhiteSpace(settings.SkuPrefix)) settingsMap["skuPrefix"] = settings.SkuPrefix;
        }

        var body = new ConnectTrayManualRequestDto
        {
            AccountLabel = accountLabel,
            StoreUrl = storeUrl,
            Code = code,
            Settings = settingsMap
        };

        var resp = await SendTenantRequestAsync(empresaId, HttpMethod.Post, "/connections/tray/manual", body, ct);
        await GarantirSucessoAsync(resp, "Conectar loja Tray manualmente", ct);

        return await resp.Content.ReadFromJsonAsync<MarketplaceConnectionDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida ao conectar loja Tray.");
    }

    public async Task<MarketplaceConnectionDto> AtualizarConfigConexaoAsync(
        int empresaId,
        string connectionId,
        TrayConnectionSettingsDto settings,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Patch,
            $"/connections/{Uri.EscapeDataString(connectionId)}/settings",
            settings,
            ct,
            IgnoreNullJsonOptions);

        await GarantirSucessoAsync(resp, "Atualizar configurações da conexão", ct);

        return await resp.Content.ReadFromJsonAsync<MarketplaceConnectionDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida ao atualizar configurações da conexão.");
    }

    public async Task ExcluirConexaoAsync(int empresaId, string connectionId, CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Delete,
            $"/connections/{Uri.EscapeDataString(connectionId)}",
            null,
            ct);

        await GarantirSucessoAsync(resp, "Excluir conexão do marketplace", ct);
    }

    public async Task<List<MarketplaceCategoryDto>> ListarCategoriasCanalAsync(
        int empresaId,
        string connectionId,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Get,
            $"/catalog/{Uri.EscapeDataString(connectionId)}/categories",
            null,
            ct);

        await GarantirSucessoAsync(resp, "Listar categorias do marketplace", ct);

        return await resp.Content.ReadFromJsonAsync<List<MarketplaceCategoryDto>>(JsonOptions, ct)
            ?? new List<MarketplaceCategoryDto>();
    }

    public async Task<SyncExistingMappingsResultDto> VincularProdutosExistentesAsync(
        int empresaId,
        string connectionId,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/catalog/{Uri.EscapeDataString(connectionId)}/sync-existing",
            new { },
            ct);

        await GarantirSucessoAsync(resp, "Conciliar produtos existentes no marketplace", ct);

        return await resp.Content.ReadFromJsonAsync<SyncExistingMappingsResultDto>(JsonOptions, ct)
            ?? new SyncExistingMappingsResultDto();
    }

    public async Task<ConnectionLogsResponseDto> ObterLogsConexaoAsync(
        int empresaId,
        string connectionId,
        int limit = 50,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Get,
            $"/connections/{Uri.EscapeDataString(connectionId)}/logs?limit={limit}",
            null,
            ct);

        await GarantirSucessoAsync(resp, "Obter logs da conexão", ct);

        return await resp.Content.ReadFromJsonAsync<ConnectionLogsResponseDto>(JsonOptions, ct)
            ?? new ConnectionLogsResponseDto();
    }

    public async Task<ConnectionTestResultDto> TestarConexaoAsync(
        int empresaId,
        string connectionId,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/connections/{Uri.EscapeDataString(connectionId)}/test",
            new { },
            ct);

        await GarantirSucessoAsync(resp, "Testar conexão do marketplace", ct);

        return await resp.Content.ReadFromJsonAsync<ConnectionTestResultDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida ao testar conexão.");
    }

    public async Task<MarketplaceConnectionDto> ForcarRefreshTokenAsync(
        int empresaId,
        string connectionId,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/connections/{Uri.EscapeDataString(connectionId)}/refresh",
            new { },
            ct);

        await GarantirSucessoAsync(resp, "Renovar token da conexão", ct);

        return await resp.Content.ReadFromJsonAsync<MarketplaceConnectionDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Resposta inválida ao renovar token.");
    }

    public async Task<List<TrayOrderStatusDto>> ListarStatusPedidoTrayAsync(
        int empresaId,
        string connectionId,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Get,
            $"/connections/{Uri.EscapeDataString(connectionId)}/tray/statuses",
            null,
            ct);

        await GarantirSucessoAsync(resp, "Listar status de pedido da Tray", ct);

        return await resp.Content.ReadFromJsonAsync<List<TrayOrderStatusDto>>(JsonOptions, ct)
            ?? new List<TrayOrderStatusDto>();
    }

    public async Task<List<DepositoOptionDto>> ListarDepositosEmpresaAsync(
        int empresaId,
        CancellationToken ct = default)
    {
        return await _context.Depositos
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.EmpresaId == empresaId && d.Ativo)
            .OrderByDescending(d => d.Padrao)
            .ThenBy(d => d.Nome)
            .Select(d => new DepositoOptionDto
            {
                Id = d.Id,
                Nome = d.Nome,
                Padrao = d.Padrao
            })
            .ToListAsync(ct);
    }

    public async Task<List<ProductMappingDto>> ListarMapeamentosAsync(
        int empresaId,
        string? connectionId = null,
        CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(connectionId)
            ? "/catalog/mappings"
            : $"/catalog/mappings?connectionId={Uri.EscapeDataString(connectionId)}";

        var resp = await SendTenantRequestAsync(empresaId, HttpMethod.Get, url, null, ct);
        await GarantirSucessoAsync(resp, "Listar mapeamentos de produtos", ct);

        return await resp.Content.ReadFromJsonAsync<List<ProductMappingDto>>(JsonOptions, ct)
            ?? new List<ProductMappingDto>();
    }

    public async Task PublicarOuAtualizarProdutoAsync(
        int empresaId,
        string connectionId,
        int produtoId,
        string? categoryId = null,
        CancellationToken ct = default)
    {
        var produto = await _context.Produtos
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == produtoId && p.EmpresaId == empresaId && p.Ativo, ct)
            ?? throw new InvalidOperationException($"Produto {produtoId} não encontrado.");

        var conexoes = await ListarConexoesAsync(empresaId, ct);
        var conn = conexoes.FirstOrDefault(c => c.Id == connectionId);

        var estoqueCalculado = await CalcularEstoqueParaConexaoAsync(empresaId, produtoId, conn, ct);

        var resolvedCategoryId = !string.IsNullOrWhiteSpace(categoryId)
            ? categoryId.Trim()
            : ResolverCategoriaTrayParaProduto(produto, conn);

        var attributes = new Dictionary<string, object>();
        if (!string.IsNullOrWhiteSpace(produto.CodigoBarras)) attributes["ean"] = produto.CodigoBarras.Trim();
        if (!string.IsNullOrWhiteSpace(produto.Ncm)) attributes["ncm"] = produto.Ncm.Trim();
        if (!string.IsNullOrWhiteSpace(produto.Marca)) attributes["brand"] = produto.Marca.Trim();
        if (produto.PesoGramas.HasValue && produto.PesoGramas.Value > 0) attributes["weight"] = produto.PesoGramas.Value;
        if (produto.AlturaCm.HasValue && produto.AlturaCm.Value > 0) attributes["height"] = produto.AlturaCm.Value;
        if (produto.LarguraCm.HasValue && produto.LarguraCm.Value > 0) attributes["width"] = produto.LarguraCm.Value;
        if (produto.ComprimentoCm.HasValue && produto.ComprimentoCm.Value > 0) attributes["length"] = produto.ComprimentoCm.Value;
        attributes["available"] = produto.Ativo;

        var publicImageUrl = ResolverImagemPublica(produto.ImagemUrl);

        var body = new UpsertMarketplaceProductRequestDto
        {
            LocalSku = ResolverLocalSku(produto),
            Title = produto.Nome,
            Description = produto.Descricao,
            Price = produto.PrecoVenda,
            Stock = estoqueCalculado,
            Images = publicImageUrl != null ? new List<string> { publicImageUrl } : null,
            CategoryId = string.IsNullOrWhiteSpace(resolvedCategoryId) ? null : resolvedCategoryId,
            Attributes = attributes.Count > 0 ? attributes : null
        };

        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/catalog/{Uri.EscapeDataString(connectionId)}/products",
            body,
            ct,
            IgnoreNullJsonOptions);

        await GarantirSucessoAsync(resp, "Publicar/atualizar produto no marketplace", ct);
    }

    public async Task SincronizarEstoqueProdutoAsync(int empresaId, int produtoId, CancellationToken ct = default)
    {
        var produto = await _context.Produtos
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == produtoId && p.EmpresaId == empresaId && p.Ativo, ct);

        if (produto == null) return;

        var localSku = ResolverLocalSku(produto);
        var mappings = await ListarMapeamentosAsync(empresaId, null, ct);
        var doProduto = mappings.Where(m =>
            string.Equals(m.LocalSku, localSku, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(produto.Codigo)
                && string.Equals(m.LocalSku, produto.Codigo.Trim(), StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (doProduto.Count == 0) return;

        var conexoes = await ListarConexoesAsync(empresaId, ct);
        var conexoesById = conexoes.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var map in doProduto)
        {
            conexoesById.TryGetValue(map.ConnectionId, out var conn);
            var estoqueCalculado = await CalcularEstoqueParaConexaoAsync(empresaId, produtoId, conn, ct);

            var body = new UpdateMarketplaceInventoryRequestDto
            {
                LocalSku = map.LocalSku,
                ExternalItemId = map.ExternalItemId,
                ExternalVariationId = string.IsNullOrWhiteSpace(map.ExternalVariationId) ? null : map.ExternalVariationId,
                Stock = estoqueCalculado,
                Price = produto.PrecoVenda
            };

            var resp = await SendTenantRequestAsync(
                empresaId,
                HttpMethod.Patch,
                $"/inventory/{Uri.EscapeDataString(map.ConnectionId)}",
                body,
                ct);

            await GarantirSucessoAsync(resp, $"Enfileirar atualização de estoque ({map.LocalSku})", ct);
        }
    }

    public async Task<List<MarketplaceOrderDto>> ListarPedidosHubAsync(
        int empresaId,
        string? connectionId = null,
        CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(connectionId)
            ? "/orders"
            : $"/orders?connectionId={Uri.EscapeDataString(connectionId)}";

        var resp = await SendTenantRequestAsync(empresaId, HttpMethod.Get, url, null, ct);
        await GarantirSucessoAsync(resp, "Listar pedidos do marketplace", ct);

        var orders = await resp.Content.ReadFromJsonAsync<List<MarketplaceOrderDto>>(JsonOptions, ct)
            ?? new List<MarketplaceOrderDto>();

        var importados = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.EmpresaId == empresaId)
            .ToListAsync(ct);

        var mapa = importados.ToDictionary(
            i => $"{i.ConnectionId}::{i.ExternalOrderId}",
            i => i.PedidoVendaId);

        foreach (var o in orders)
        {
            if (mapa.TryGetValue($"{o.ConnectionId}::{o.ExternalOrderId}", out var pedidoVendaId))
            {
                o.JaImportadoNoErp = true;
                o.PedidoVendaId = pedidoVendaId;
            }
        }

        return orders;
    }

    public async Task<ImportacaoPedidosResultadoDto> SincronizarEImportarPedidosAsync(
        int empresaId,
        string connectionId,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/orders/{Uri.EscapeDataString(connectionId)}/sync",
            new { },
            ct);

        await GarantirSucessoAsync(resp, "Sincronizar pedidos do marketplace", ct);

        var syncResult = await resp.Content.ReadFromJsonAsync<SyncOrdersResponseDto>(JsonOptions, ct)
            ?? new SyncOrdersResponseDto();

        var resultado = new ImportacaoPedidosResultadoDto
        {
            SincronizadosDaApi = syncResult.SyncedCount
        };

        foreach (var order in syncResult.Orders)
        {
            var jaExiste = await _context.PedidosMarketplaceImportados
                .IgnoreQueryFilters()
                .AnyAsync(p => p.EmpresaId == empresaId
                    && p.ConnectionId == order.ConnectionId
                    && p.ExternalOrderId == order.ExternalOrderId, ct);

            if (jaExiste)
            {
                resultado.IgnoradosDuplicados++;
                continue;
            }

            await ImportarPedidoParaVendasAsync(empresaId, order, ct);
            resultado.ImportadosNoErp++;
        }

        var config = await _context.EmpresaMarketplaceConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId, ct);
        if (config != null)
        {
            config.UltimaSincronizacaoPedidos = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
        }

        return resultado;
    }

    public async Task EnviarRastreioAsync(
        int empresaId,
        string connectionId,
        string externalOrderId,
        string trackingCode,
        string? carrier = null,
        CancellationToken ct = default)
    {
        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Patch,
            $"/orders/{Uri.EscapeDataString(connectionId)}/{Uri.EscapeDataString(externalOrderId)}/tracking",
            new { trackingCode, carrier },
            ct);

        await GarantirSucessoAsync(resp, "Enviar código de rastreio", ct);
    }

    private async Task ImportarPedidoParaVendasAsync(int empresaId, MarketplaceOrderDto order, CancellationToken ct)
    {
        var clienteId = await ObterOuCriarClienteMarketplaceAsync(empresaId, order.BuyerData, ct);

        var ano = DateTime.UtcNow.Year;
        var prefixo = $"PED-{ano}-";
        var ultimoNumero = await _context.PedidosVenda
            .IgnoreQueryFilters()
            .Where(p => p.EmpresaId == empresaId && p.Numero.StartsWith(prefixo))
            .OrderByDescending(p => p.Numero)
            .Select(p => p.Numero)
            .FirstOrDefaultAsync(ct);

        int seq = 1;
        if (ultimoNumero != null && int.TryParse(ultimoNumero.Replace(prefixo, ""), out var parsed))
            seq = parsed + 1;

        var numeroPedido = $"{prefixo}{seq:D4}";

        var depositoId = await _context.Depositos
            .IgnoreQueryFilters()
            .Where(d => d.EmpresaId == empresaId && d.Ativo)
            .OrderByDescending(d => d.Padrao)
            .ThenBy(d => d.Id)
            .Select(d => (int?)d.Id)
            .FirstOrDefaultAsync(ct);

        var pedido = new PedidoVenda
        {
            EmpresaId = empresaId,
            Numero = numeroPedido,
            ClienteId = clienteId,
            DataPedido = order.PlacedAt == default ? DateTime.UtcNow : DateTime.SpecifyKind(order.PlacedAt, DateTimeKind.Utc),
            Status = StatusPedidoVenda.Aprovado,
            DataAprovacao = DateTime.UtcNow,
            DepositoId = depositoId,
            ValorBruto = order.TotalAmount,
            ValorTotal = order.TotalAmount,
            Observacao = $"Importado do marketplace {order.Channel} (Pedido #{order.ExternalOrderId})"
        };

        var skus = order.Items
            .Select(i => i.LocalSku ?? i.Sku)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var produtos = await _context.Produtos
            .IgnoreQueryFilters()
            .Where(p => p.EmpresaId == empresaId && p.Ativo && skus.Contains(p.Codigo))
            .ToListAsync(ct);

        foreach (var item in order.Items)
        {
            var sku = item.LocalSku ?? item.Sku;
            var prod = string.IsNullOrWhiteSpace(sku)
                ? null
                : produtos.FirstOrDefault(p => string.Equals(p.Codigo, sku, StringComparison.OrdinalIgnoreCase));

            var subTotal = item.Quantity * item.UnitPrice;
            pedido.Itens.Add(new PedidoVendaItem
            {
                EmpresaId = empresaId,
                TipoItem = TipoItemVenda.Produto,
                ProdutoId = prod?.Id,
                Descricao = !string.IsNullOrWhiteSpace(item.Title) ? item.Title : (prod?.Nome ?? sku ?? "Item Marketplace"),
                Quantidade = item.Quantity <= 0 ? 1 : item.Quantity,
                PrecoUnitario = item.UnitPrice,
                SubTotal = subTotal
            });
        }

        _context.PedidosVenda.Add(pedido);
        await _context.SaveChangesAsync(ct);

        if (depositoId.HasValue)
        {
            foreach (var item in pedido.Itens.Where(i => i.ProdutoId.HasValue))
            {
                var estoque = await _context.EstoqueProdutos
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ep => ep.EmpresaId == empresaId && ep.ProdutoId == item.ProdutoId!.Value && ep.DepositoId == depositoId.Value, ct);

                var prod = produtos.FirstOrDefault(p => p.Id == item.ProdutoId!.Value);
                decimal custoUnitario = estoque?.CustoMedio > 0
                    ? estoque.CustoMedio
                    : (prod?.PrecoCusto ?? 0m);

                if (estoque != null)
                {
                    estoque.Quantidade -= item.Quantidade;
                }
                else
                {
                    _logger.LogWarning(
                        "Saldo de estoque não encontrado para Produto {ProdutoId} no Depósito {DepositoId} ao importar pedido marketplace {ExternalOrderId}.",
                        item.ProdutoId, depositoId.Value, order.ExternalOrderId);
                }

                _context.MovimentacoesEstoque.Add(new MovimentacaoEstoque
                {
                    EmpresaId = empresaId,
                    ProdutoId = item.ProdutoId!.Value,
                    DepositoOrigemId = depositoId.Value,
                    Tipo = TipoMovimentacaoEstoque.Saida,
                    Origem = OrigemMovimentacaoEstoque.Venda,
                    Quantidade = item.Quantidade,
                    CustoUnitario = custoUnitario,
                    CustoTotal = Math.Round(item.Quantidade * custoUnitario, 2),
                    DataMovimentacao = DateTime.UtcNow,
                    DocumentoOrigem = pedido.Numero,
                    DocumentoOrigemId = pedido.Id,
                    Observacao = $"Baixa automática - Marketplace {order.Channel} (#{order.ExternalOrderId})"
                });
            }
        }

        if (pedido.ValorTotal > 0)
        {
            var hoje = DateTime.UtcNow.Date;
            _context.ContasReceber.Add(new ContaReceber
            {
                EmpresaId = empresaId,
                ClienteId = pedido.ClienteId,
                Descricao = $"Venda Marketplace {order.Channel} - {pedido.Numero}",
                NumeroDocumento = pedido.Numero,
                ValorOriginal = pedido.ValorTotal,
                ValorRecebido = 0m,
                SaldoRestante = pedido.ValorTotal,
                DataEmissao = DateTime.UtcNow,
                DataVencimento = hoje,
                DataCompetencia = hoje,
                Status = StatusContaFinanceira.Pendente,
                NumeroParcela = 1,
                TotalParcelas = 1,
                IdParcelamento = Guid.NewGuid(),
                Observacoes = $"Gerado automaticamente na importação do marketplace {order.Channel} (Pedido #{order.ExternalOrderId})."
            });
        }

        _context.PedidosMarketplaceImportados.Add(new PedidoMarketplaceImportado
        {
            EmpresaId = empresaId,
            ConnectionId = order.ConnectionId,
            Channel = order.Channel,
            ExternalOrderId = order.ExternalOrderId,
            PedidoVendaId = pedido.Id,
            ImportadoEm = DateTime.UtcNow
        });

        await _context.SaveChangesAsync(ct);
    }

    private async Task<int> ObterOuCriarClienteMarketplaceAsync(
        int empresaId,
        MarketplaceOrderBuyerDto? buyer,
        CancellationToken ct)
    {
        var doc = buyer?.Document?.Trim();
        if (!string.IsNullOrWhiteSpace(doc))
        {
            var existente = await _context.Clientes
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.CpfCnpj == doc && c.Ativo, ct);
            if (existente != null) return existente.Id;
        }

        var nome = string.IsNullOrWhiteSpace(buyer?.Name) ? "Consumidor Marketplace" : buyer.Name.Trim();
        var docFinal = string.IsNullOrWhiteSpace(doc) ? $"MKT-{Guid.NewGuid():N}"[..14] : doc;

        if (string.IsNullOrWhiteSpace(doc))
        {
            var generico = await _context.Clientes
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Nome == nome && c.Ativo, ct);
            if (generico != null) return generico.Id;
        }

        var cliente = new Cliente
        {
            EmpresaId = empresaId,
            Nome = nome,
            TipoPessoa = docFinal.Length > 11 ? TipoPessoa.Juridica : TipoPessoa.Fisica,
            CpfCnpj = docFinal,
            Email = buyer?.Email,
            Telefone = buyer?.Phone,
            Observacoes = "Cadastrado automaticamente via integração de Marketplace"
        };

        _context.Clientes.Add(cliente);
        await _context.SaveChangesAsync(ct);
        return cliente.Id;
    }

    private static string ResolverLocalSku(Produto produto)
        => !string.IsNullOrWhiteSpace(produto.Codigo) ? produto.Codigo.Trim() : $"ERP-{produto.Id}";

    private static int? ObterDepositoIdMetadata(MarketplaceConnectionDto? conn)
    {
        if (conn?.Metadata == null || !conn.Metadata.TryGetValue("depositoId", out var elem)) return null;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var val)) return val;
        if (elem.ValueKind == JsonValueKind.String && int.TryParse(elem.GetString(), out var parsed)) return parsed;
        return null;
    }

    private static int ObterMargemSegurancaMetadata(MarketplaceConnectionDto? conn)
    {
        if (conn?.Metadata == null || !conn.Metadata.TryGetValue("margemSeguranca", out var elem)) return 0;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var val)) return Math.Max(0, val);
        if (elem.ValueKind == JsonValueKind.String && int.TryParse(elem.GetString(), out var parsed)) return Math.Max(0, parsed);
        return 0;
    }

    private static string? ObterDefaultCategoryIdMetadata(MarketplaceConnectionDto? conn)
    {
        if (conn?.Metadata == null || !conn.Metadata.TryGetValue("defaultCategoryId", out var elem)) return null;
        if (elem.ValueKind == JsonValueKind.String)
        {
            var s = elem.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        if (elem.ValueKind == JsonValueKind.Number) return elem.GetRawText();
        return null;
    }

    private static Dictionary<string, string> ObterCategoryMappingsMetadata(MarketplaceConnectionDto? conn)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (conn?.Metadata == null || !conn.Metadata.TryGetValue("categoryMappings", out var elem)) return result;
        if (elem.ValueKind != JsonValueKind.Object) return result;

        foreach (var prop in elem.EnumerateObject())
        {
            var val = prop.Value.ValueKind == JsonValueKind.String
                ? prop.Value.GetString()?.Trim()
                : prop.Value.ValueKind == JsonValueKind.Number
                    ? prop.Value.GetRawText()
                    : null;
            if (!string.IsNullOrWhiteSpace(val))
            {
                result[prop.Name] = val;
            }
        }
        return result;
    }

    private static string? ResolverCategoriaTrayParaProduto(Produto produto, MarketplaceConnectionDto? conn)
    {
        if (produto.CategoriaId.HasValue)
        {
            var map = ObterCategoryMappingsMetadata(conn);
            if (map.TryGetValue(produto.CategoriaId.Value.ToString(), out var mappedId) && !string.IsNullOrWhiteSpace(mappedId))
            {
                return mappedId;
            }
        }
        return ObterDefaultCategoryIdMetadata(conn);
    }

    private async Task<decimal> CalcularEstoqueParaConexaoAsync(
        int empresaId,
        int produtoId,
        MarketplaceConnectionDto? conn,
        CancellationToken ct)
    {
        var depositoId = ObterDepositoIdMetadata(conn);
        var margem = ObterMargemSegurancaMetadata(conn);

        var query = _context.EstoqueProdutos
            .IgnoreQueryFilters()
            .Where(e => e.EmpresaId == empresaId && e.ProdutoId == produtoId && e.Ativo);

        if (depositoId.HasValue)
        {
            query = query.Where(e => e.DepositoId == depositoId.Value);
        }

        var saldo = await query.SumAsync(e => (decimal?)e.Quantidade, ct) ?? 0m;
        return Math.Max(0m, Math.Floor(saldo - margem));
    }

    private string? ResolverImagemPublica(string? imagemUrl)
    {
        if (string.IsNullOrWhiteSpace(imagemUrl)) return null;
        var trimmed = imagemUrl.Trim();

        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return IsLocalHostUrl(trimmed) ? null : trimmed;
        }

        if (trimmed.StartsWith('/'))
        {
            var baseUrl = _options.PublicBaseUrl?.Trim();
            if (!string.IsNullOrWhiteSpace(baseUrl)
                && baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !IsLocalHostUrl(baseUrl))
            {
                return $"{baseUrl.TrimEnd('/')}{trimmed}";
            }
        }

        return null;
    }

    private static bool IsLocalHostUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return true;
        var host = uri.Host.ToLowerInvariant();
        return host == "localhost" || host == "127.0.0.1" || host == "::1";
    }

    private async Task<HttpResponseMessage> SendTenantRequestAsync(
        int empresaId,
        HttpMethod method,
        string path,
        object? body,
        CancellationToken ct,
        JsonSerializerOptions? serializerOptions = null)
    {
        var config = await ObterConfigEmpresaAsync(empresaId, ct)
            ?? throw new InvalidOperationException("Esta empresa ainda não possui um Tenant configurado na api_integracoes.");

        var apiPath = path.StartsWith("/v1/", StringComparison.OrdinalIgnoreCase) ? path : $"/v1{path}";
        using var req = new HttpRequestMessage(method, apiPath);
        req.Headers.Add("X-Api-Key", config.ApiKey);

        if (body != null)
            req.Content = JsonContent.Create(body, options: serializerOptions);

        return await _http.SendAsync(req, ct);
    }

    private static async Task GarantirSucessoAsync(HttpResponseMessage resp, string acao, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;

        var detalhe = await resp.Content.ReadAsStringAsync(ct);
        throw new InvalidOperationException($"Falha ao {acao} (HTTP {(int)resp.StatusCode}): {detalhe}");
    }
}
