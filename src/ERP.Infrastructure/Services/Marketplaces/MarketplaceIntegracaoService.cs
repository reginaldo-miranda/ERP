using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ERP.Application.Common.Interfaces;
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

    private static readonly string[] DefaultTrayStatusPagos = ["A ENVIAR", "A ENVIAR VINDI", "A ENVIAR YAPAY"];

    private readonly HttpClient _http;
    private readonly ApplicationDbContext _context;
    private readonly ApiIntegracoesOptions _options;
    private readonly ICepService _cepService;
    private readonly ILogger<MarketplaceIntegracaoService> _logger;

    public MarketplaceIntegracaoService(
        HttpClient http,
        ApplicationDbContext context,
        IOptions<ApiIntegracoesOptions> options,
        ICepService cepService,
        ILogger<MarketplaceIntegracaoService> logger)
    {
        _http = http;
        _context = context;
        _options = options.Value;
        _cepService = cepService;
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

        var conexoes = await ListarConexoesAsync(empresaId, ct);
        var conexoesById = conexoes.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        var importados = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(p => p.PedidoVenda)
            .Include(p => p.NotaFiscal)
            .Where(p => p.EmpresaId == empresaId)
            .ToListAsync(ct);

        var pedidoVendaIds = importados.Select(i => i.PedidoVendaId).Distinct().ToList();
        var notasPorPedido = pedidoVendaIds.Count > 0
            ? await _context.NotasFiscais
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(n => n.EmpresaId == empresaId && n.PedidoVendaId.HasValue && pedidoVendaIds.Contains(n.PedidoVendaId.Value) && n.Ativo)
                .OrderByDescending(n => n.Id)
                .ToListAsync(ct)
            : new List<Domain.Core.Entities.Fiscal.NotaFiscal>();

        var ultimaNotaPorPedido = notasPorPedido
            .GroupBy(n => n.PedidoVendaId!.Value)
            .ToDictionary(
                g => g.Key,
                g => g.FirstOrDefault(n => n.Status == StatusNotaFiscal.Autorizada) ?? g.First());

        var mapa = importados.ToDictionary(
            i => $"{i.ConnectionId}::{i.ExternalOrderId}",
            StringComparer.OrdinalIgnoreCase);

        foreach (var o in orders)
        {
            conexoesById.TryGetValue(o.ConnectionId, out var conn);
            PreencherTotaisDerivados(o);
            o.ElegivelImportacaoAutomatica = EhStatusPago(o.Status, conn);

            if (!string.IsNullOrWhiteSpace(o.ShippingData?.TrackingCode))
                o.CodigoRastreio = o.ShippingData.TrackingCode;
            if (!string.IsNullOrWhiteSpace(o.ShippingData?.Carrier))
                o.Transportadora = o.ShippingData.Carrier;
            if (!string.IsNullOrWhiteSpace(o.ShippingData?.TrackingUrl))
                o.UrlRastreio = o.ShippingData.TrackingUrl;

            if (mapa.TryGetValue($"{o.ConnectionId}::{o.ExternalOrderId}", out var imp))
            {
                o.JaImportadoNoErp = true;
                o.PedidoVendaId = imp.PedidoVendaId;
                o.PedidoVendaNumero = imp.PedidoVenda?.Numero;
                o.PedidoVendaStatus = imp.PedidoVenda?.Status.ToString();

                o.ExternalInvoiceId = imp.ExternalInvoiceId;
                o.NotaFiscalEnviadaEm = imp.NotaFiscalEnviadaEm;
                o.ErroEnvioNotaFiscal = imp.ErroEnvioNotaFiscal;

                if (!string.IsNullOrWhiteSpace(imp.CodigoRastreio)) o.CodigoRastreio = imp.CodigoRastreio;
                if (!string.IsNullOrWhiteSpace(imp.Transportadora)) o.Transportadora = imp.Transportadora;
                if (!string.IsNullOrWhiteSpace(imp.UrlRastreio)) o.UrlRastreio = imp.UrlRastreio;
                o.DataEnvioRastreio = imp.DataEnvioRastreio;

                o.StatusExpedicao = imp.StatusExpedicao;
                o.PickingImpressoEm = imp.PickingImpressoEm;
                o.DanfeImpressaEm = imp.DanfeImpressaEm;
                o.DespachadoEm = imp.DespachadoEm;

                o.PossuiItensSemVinculo = imp.PossuiItensSemVinculo;
                o.AlertaCancelamentoPendente = imp.AlertaCancelamentoPendente;
                o.MotivoAlerta = imp.MotivoAlerta;

                if (ultimaNotaPorPedido.TryGetValue(imp.PedidoVendaId, out var nf))
                {
                    o.NotaFiscalId = nf.Id;
                    o.NotaFiscalNumero = nf.Numero;
                    o.NotaFiscalSerie = nf.Serie;
                    o.NotaFiscalChave = nf.ChaveAcesso;
                    o.NotaFiscalStatus = nf.Status.ToString();
                }
                else if (imp.NotaFiscal != null)
                {
                    o.NotaFiscalId = imp.NotaFiscal.Id;
                    o.NotaFiscalNumero = imp.NotaFiscal.Numero;
                    o.NotaFiscalSerie = imp.NotaFiscal.Serie;
                    o.NotaFiscalChave = imp.NotaFiscal.ChaveAcesso;
                    o.NotaFiscalStatus = imp.NotaFiscal.Status.ToString();
                }
            }
        }

        return orders;
    }

    public async Task<ImportacaoPedidosResultadoDto> SincronizarEImportarPedidosAsync(
        int empresaId,
        string connectionId,
        DateTime? updatedSince = null,
        CancellationToken ct = default)
    {
        object payload = updatedSince.HasValue
            ? new { updatedSince = updatedSince.Value.ToUniversalTime().ToString("O") }
            : new { };

        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Post,
            $"/orders/{Uri.EscapeDataString(connectionId)}/sync",
            payload,
            ct);

        await GarantirSucessoAsync(resp, "Sincronizar pedidos do marketplace", ct);

        var syncResult = await resp.Content.ReadFromJsonAsync<SyncOrdersResponseDto>(JsonOptions, ct)
            ?? new SyncOrdersResponseDto();

        var conexoes = await ListarConexoesAsync(empresaId, ct);
        var conn = conexoes.FirstOrDefault(c => c.Id == connectionId);
        var mappings = await ListarMapeamentosAsync(empresaId, connectionId, ct);

        var resultado = new ImportacaoPedidosResultadoDto
        {
            SincronizadosDaApi = syncResult.SyncedCount
        };

        foreach (var order in syncResult.Orders)
        {
            await ProcessarPedidoSincronizadoAsync(empresaId, conn, order, mappings, importarForcado: false, resultado, ct);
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

    public async Task<int> ImportarPedidoManualAsync(
        int empresaId,
        string connectionId,
        string externalOrderId,
        CancellationToken ct = default)
    {
        var existente = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.EmpresaId == empresaId
                && p.ConnectionId == connectionId
                && p.ExternalOrderId == externalOrderId, ct);

        if (existente != null)
            return existente.PedidoVendaId;

        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Get,
            $"/orders/{Uri.EscapeDataString(connectionId)}/{Uri.EscapeDataString(externalOrderId)}",
            null,
            ct);
        await GarantirSucessoAsync(resp, $"Obter pedido marketplace #{externalOrderId}", ct);

        var order = await resp.Content.ReadFromJsonAsync<MarketplaceOrderDto>(JsonOptions, ct)
            ?? throw new InvalidOperationException($"Pedido #{externalOrderId} não encontrado no hub.");

        var conexoes = await ListarConexoesAsync(empresaId, ct);
        var conn = conexoes.FirstOrDefault(c => c.Id == connectionId);
        var mappings = await ListarMapeamentosAsync(empresaId, connectionId, ct);

        return await ImportarPedidoParaVendasAsync(empresaId, conn, order, mappings, ct);
    }

    public async Task ProcessarEventoPedidoWebhookAsync(
        string tenantId,
        string connectionId,
        string channel,
        string externalOrderId,
        MarketplaceOrderDto? order,
        CancellationToken ct = default)
    {
        var config = await _context.EmpresaMarketplaceConfigs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Ativo, ct);

        if (config == null)
        {
            _logger.LogWarning("Webhook recebido para TenantId {TenantId}, mas nenhuma empresa ativa no ERP foi encontrada.", tenantId);
            return;
        }

        var empresaId = config.EmpresaId;
        if (order == null)
        {
            var resp = await SendTenantRequestAsync(
                empresaId,
                HttpMethod.Get,
                $"/orders/{Uri.EscapeDataString(connectionId)}/{Uri.EscapeDataString(externalOrderId)}",
                null,
                ct);
            await GarantirSucessoAsync(resp, $"Obter pedido #{externalOrderId} via webhook", ct);
            order = await resp.Content.ReadFromJsonAsync<MarketplaceOrderDto>(JsonOptions, ct);
        }

        if (order == null) return;
        if (string.IsNullOrWhiteSpace(order.ConnectionId)) order.ConnectionId = connectionId;
        if (string.IsNullOrWhiteSpace(order.Channel)) order.Channel = channel;
        if (string.IsNullOrWhiteSpace(order.ExternalOrderId)) order.ExternalOrderId = externalOrderId;

        var conexoes = await ListarConexoesAsync(empresaId, ct);
        var conn = conexoes.FirstOrDefault(c => c.Id == connectionId);
        var mappings = await ListarMapeamentosAsync(empresaId, connectionId, ct);

        var resultado = new ImportacaoPedidosResultadoDto { SincronizadosDaApi = 1 };
        await ProcessarPedidoSincronizadoAsync(empresaId, conn, order, mappings, importarForcado: false, resultado, ct);
    }

    public async Task EnviarRastreioAsync(
        int empresaId,
        string connectionId,
        string externalOrderId,
        EnviarRastreioRequestDto request,
        CancellationToken ct = default)
    {
        var sendingDate = string.IsNullOrWhiteSpace(request.SendingDate)
            ? DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : request.SendingDate.Trim();

        var body = new Dictionary<string, object?>
        {
            ["trackingCode"] = request.TrackingCode.Trim(),
            ["sendingDate"] = sendingDate,
            ["markAsShipped"] = request.MarkAsShipped
        };
        if (!string.IsNullOrWhiteSpace(request.Carrier)) body["carrier"] = request.Carrier.Trim();
        if (!string.IsNullOrWhiteSpace(request.TrackingUrl)) body["trackingUrl"] = request.TrackingUrl.Trim();

        var resp = await SendTenantRequestAsync(
            empresaId,
            HttpMethod.Patch,
            $"/orders/{Uri.EscapeDataString(connectionId)}/{Uri.EscapeDataString(externalOrderId)}/tracking",
            body,
            ct,
            IgnoreNullJsonOptions);

        await GarantirSucessoAsync(resp, "Enviar código de rastreio", ct);

        string? novoStatus = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("status", out var statusElem) && statusElem.ValueKind == JsonValueKind.String)
                novoStatus = statusElem.GetString();
        }
        catch
        {
            // Resposta opcional sem campo status
        }

        var imp = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.EmpresaId == empresaId
                && p.ConnectionId == connectionId
                && p.ExternalOrderId == externalOrderId, ct);

        if (imp != null)
        {
            imp.CodigoRastreio = request.TrackingCode.Trim();
            imp.Transportadora = string.IsNullOrWhiteSpace(request.Carrier) ? null : request.Carrier.Trim();
            imp.UrlRastreio = string.IsNullOrWhiteSpace(request.TrackingUrl) ? null : request.TrackingUrl.Trim();
            imp.DataEnvioRastreio = DateTime.TryParseExact(sendingDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedDate)
                ? parsedDate
                : DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(novoStatus))
                imp.StatusCanal = novoStatus;
            if (imp.StatusExpedicao < StatusExpedicaoMarketplace.Despachado)
            {
                imp.StatusExpedicao = StatusExpedicaoMarketplace.Despachado;
                imp.DespachadoEm ??= DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(ct);
        }
    }

    public async Task<EnviarNotaFiscalResultDto> EnviarNotaFiscalPorPedidoMarketplaceAsync(
        int empresaId,
        string connectionId,
        string externalOrderId,
        bool forcarReenvio = false,
        CancellationToken ct = default)
    {
        var imp = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.EmpresaId == empresaId
                && p.ConnectionId == connectionId
                && p.ExternalOrderId == externalOrderId, ct);

        if (imp == null)
        {
            return new EnviarNotaFiscalResultDto
            {
                Sucesso = false,
                Mensagem = "Pedido ainda não importado no ERP."
            };
        }

        var nota = await _context.NotasFiscais
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(n => n.EmpresaId == empresaId
                && n.PedidoVendaId == imp.PedidoVendaId
                && n.Modelo == ModeloDocumentoFiscal.NFe
                && n.Status == StatusNotaFiscal.Autorizada
                && n.Ativo)
            .OrderByDescending(n => n.Id)
            .FirstOrDefaultAsync(ct);

        if (nota == null)
        {
            return new EnviarNotaFiscalResultDto
            {
                Sucesso = false,
                Mensagem = "Nenhuma NF-e autorizada encontrada para este pedido."
            };
        }

        return await EnviarNotaFiscalPedidoAsync(empresaId, nota.Id, forcarReenvio, ct);
    }

    public async Task<EnviarNotaFiscalResultDto> EnviarNotaFiscalPedidoAsync(
        int empresaId,
        int notaFiscalId,
        bool forcarReenvio = false,
        CancellationToken ct = default)
    {
        var nota = await _context.NotasFiscais
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(n => n.Id == notaFiscalId && n.EmpresaId == empresaId, ct);

        if (nota == null || !nota.PedidoVendaId.HasValue)
        {
            return new EnviarNotaFiscalResultDto { Sucesso = false, Mensagem = "Nota fiscal não vinculada a pedido de venda." };
        }

        if (nota.Modelo != ModeloDocumentoFiscal.NFe || nota.Status != StatusNotaFiscal.Autorizada)
        {
            return new EnviarNotaFiscalResultDto { Sucesso = false, Mensagem = "Apenas NF-e (modelo 55) autorizada pode ser enviada ao marketplace." };
        }

        var imp = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.EmpresaId == empresaId && p.PedidoVendaId == nota.PedidoVendaId.Value, ct);

        if (imp == null)
        {
            return new EnviarNotaFiscalResultDto { Sucesso = false, Mensagem = "Pedido não pertence a um marketplace integrado." };
        }

        if (imp.NotaFiscalEnviadaEm.HasValue && imp.NotaFiscalId == nota.Id && !forcarReenvio)
        {
            return new EnviarNotaFiscalResultDto
            {
                Sucesso = true,
                Mensagem = "NF-e já enviada anteriormente para o marketplace.",
                ExternalInvoiceId = imp.ExternalInvoiceId
            };
        }

        var chaveLimpa = new string((nota.ChaveAcesso ?? string.Empty).Where(char.IsDigit).ToArray());
        if (chaveLimpa.Length != 44)
        {
            var erroChave = "Chave de acesso da NF-e inválida (deve conter 44 dígitos).";
            imp.NotaFiscalId = nota.Id;
            imp.ErroEnvioNotaFiscal = erroChave;
            await _context.SaveChangesAsync(ct);
            return new EnviarNotaFiscalResultDto { Sucesso = false, Mensagem = erroChave };
        }

        var payload = new SendOrderInvoiceRequestDto
        {
            Number = nota.Numero.ToString(CultureInfo.InvariantCulture),
            Serie = nota.Serie.ToString(CultureInfo.InvariantCulture),
            Key = chaveLimpa,
            Value = nota.ValorTotalNota,
            IssueDate = nota.DataEmissao.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };

        try
        {
            var resp = await SendTenantRequestAsync(
                empresaId,
                HttpMethod.Post,
                $"/orders/{Uri.EscapeDataString(imp.ConnectionId)}/{Uri.EscapeDataString(imp.ExternalOrderId)}/invoice",
                payload,
                ct,
                IgnoreNullJsonOptions);

            await GarantirSucessoAsync(resp, "Enviar NF-e para o marketplace", ct);

            var apiRes = await resp.Content.ReadFromJsonAsync<SendOrderInvoiceApiResponseDto>(JsonOptions, ct);

            imp.NotaFiscalId = nota.Id;
            imp.ExternalInvoiceId = apiRes?.ExternalInvoiceId;
            imp.NotaFiscalEnviadaEm = DateTime.UtcNow;
            imp.ErroEnvioNotaFiscal = null;
            await _context.SaveChangesAsync(ct);

            return new EnviarNotaFiscalResultDto
            {
                Sucesso = true,
                Mensagem = "NF-e enviada com sucesso para o marketplace.",
                ExternalInvoiceId = apiRes?.ExternalInvoiceId
            };
        }
        catch (Exception ex)
        {
            var msg = ex.Message.Length > 490 ? ex.Message[..490] : ex.Message;
            imp.NotaFiscalId = nota.Id;
            imp.ErroEnvioNotaFiscal = msg;
            await _context.SaveChangesAsync(ct);

            return new EnviarNotaFiscalResultDto
            {
                Sucesso = false,
                Mensagem = msg
            };
        }
    }

    public async Task<bool> CancelarPedidoMarketplaceNoErpAsync(
        int empresaId,
        int pedidoVendaId,
        string motivo,
        CancellationToken ct = default)
    {
        var pedido = await _context.PedidosVenda
            .IgnoreQueryFilters()
            .Include(p => p.Itens)
            .Include(p => p.Faturamentos)
            .FirstOrDefaultAsync(p => p.Id == pedidoVendaId && p.EmpresaId == empresaId, ct);

        if (pedido == null)
            throw new KeyNotFoundException($"Pedido de venda #{pedidoVendaId} não encontrado.");

        if (pedido.Status == StatusPedidoVenda.Cancelado)
            return true;

        var notasAtivas = await _context.NotasFiscais
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(n => n.EmpresaId == empresaId
                && n.PedidoVendaId == pedidoVendaId
                && n.Ativo
                && n.Status != StatusNotaFiscal.Cancelada)
            .ToListAsync(ct);

        if (notasAtivas.Any(n => n.Status == StatusNotaFiscal.Autorizada))
        {
            throw new InvalidOperationException("Existe NF-e autorizada vinculada a este pedido. Cancele a NF-e no módulo Fiscal antes de cancelar o pedido.");
        }

        if (pedido.Status == StatusPedidoVenda.Faturado)
        {
            var faturamentoAtivo = pedido.Faturamentos
                .FirstOrDefault(f => f.Status == StatusFaturamento.Emitido);

            if (faturamentoAtivo != null)
            {
                var contasReceber = await _context.ContasReceber
                    .IgnoreQueryFilters()
                    .Where(c => c.EmpresaId == empresaId && c.IdParcelamento == faturamentoAtivo.IdParcelamento)
                    .ToListAsync(ct);

                if (contasReceber.Any(c => c.Status == StatusContaFinanceira.Paga || c.ValorRecebido > 0))
                {
                    throw new InvalidOperationException("Existem parcelas já recebidas no Financeiro. Estorne a baixa manualmente antes de cancelar o pedido.");
                }

                foreach (var conta in contasReceber)
                {
                    conta.Status = StatusContaFinanceira.Cancelada;
                }

                await EstornarEstoquePedidoAsync(empresaId, pedido, motivo, ct);

                faturamentoAtivo.Status = StatusFaturamento.Cancelado;
                faturamentoAtivo.DataCancelamento = DateTime.UtcNow;
            }
        }

        pedido.Status = StatusPedidoVenda.Cancelado;
        pedido.DataCancelamento = DateTime.UtcNow;
        pedido.MotivoCancelamento = motivo;

        var imp = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.EmpresaId == empresaId && p.PedidoVendaId == pedidoVendaId, ct);

        if (imp != null)
        {
            imp.AlertaCancelamentoPendente = false;
            imp.MotivoAlerta = null;
        }

        await _context.SaveChangesAsync(ct);
        return true;
    }

    public async Task AtualizarStatusExpedicaoLoteAsync(
        int empresaId,
        IReadOnlyList<int> pedidoVendaIds,
        StatusExpedicaoMarketplace novoStatus,
        CancellationToken ct = default)
    {
        var ids = pedidoVendaIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return;

        var registros = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .Where(p => p.EmpresaId == empresaId && ids.Contains(p.PedidoVendaId))
            .ToListAsync(ct);

        if (registros.Count == 0) return;

        foreach (var imp in registros)
        {
            imp.StatusExpedicao = novoStatus;
            if (novoStatus == StatusExpedicaoMarketplace.Despachado)
                imp.DespachadoEm ??= DateTime.UtcNow;
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task RegistrarImpressaoPickingAsync(
        int empresaId,
        IReadOnlyList<int> pedidoVendaIds,
        CancellationToken ct = default)
    {
        var ids = pedidoVendaIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return;

        var registros = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .Where(p => p.EmpresaId == empresaId && ids.Contains(p.PedidoVendaId))
            .ToListAsync(ct);

        if (registros.Count == 0) return;

        var agora = DateTime.UtcNow;
        foreach (var imp in registros)
        {
            imp.PickingImpressoEm = agora;
            if (imp.StatusExpedicao == StatusExpedicaoMarketplace.Pendente)
                imp.StatusExpedicao = StatusExpedicaoMarketplace.EmSeparacao;
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task RegistrarImpressaoDanfeAsync(
        int empresaId,
        IReadOnlyList<int> pedidoVendaIds,
        CancellationToken ct = default)
    {
        var ids = pedidoVendaIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return;

        var registros = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .Where(p => p.EmpresaId == empresaId && ids.Contains(p.PedidoVendaId))
            .ToListAsync(ct);

        if (registros.Count == 0) return;

        var agora = DateTime.UtcNow;
        foreach (var imp in registros)
        {
            imp.DanfeImpressaEm = agora;
            if (imp.StatusExpedicao < StatusExpedicaoMarketplace.ProntoEnvio)
                imp.StatusExpedicao = StatusExpedicaoMarketplace.ProntoEnvio;
        }

        await _context.SaveChangesAsync(ct);
    }

    private async Task ProcessarPedidoSincronizadoAsync(
        int empresaId,
        MarketplaceConnectionDto? conn,
        MarketplaceOrderDto order,
        List<ProductMappingDto> mappings,
        bool importarForcado,
        ImportacaoPedidosResultadoDto resultado,
        CancellationToken ct)
    {
        var existente = await _context.PedidosMarketplaceImportados
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.EmpresaId == empresaId
                && p.ConnectionId == order.ConnectionId
                && p.ExternalOrderId == order.ExternalOrderId, ct);

        if (existente != null)
        {
            resultado.IgnoradosDuplicados++;
            await ProcessarAtualizacaoStatusPedidoImportadoAsync(empresaId, existente, order, resultado, ct);
            return;
        }

        if (!importarForcado && !EhStatusPago(order.Status, conn))
        {
            resultado.IgnoradosPorStatus++;
            return;
        }

        try
        {
            await ImportarPedidoParaVendasAsync(empresaId, conn, order, mappings, ct);
            resultado.ImportadosNoErp++;
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("23505") == true
            || ex.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation(
                "Pedido marketplace {ExternalOrderId} já havia sido importado simultaneamente por webhook/sync.",
                order.ExternalOrderId);
            resultado.IgnoradosDuplicados++;
        }
    }

    private async Task ProcessarAtualizacaoStatusPedidoImportadoAsync(
        int empresaId,
        PedidoMarketplaceImportado imp,
        MarketplaceOrderDto order,
        ImportacaoPedidosResultadoDto resultado,
        CancellationToken ct)
    {
        imp.StatusCanal = order.Status;
        if (!string.IsNullOrWhiteSpace(order.ShippingData?.TrackingCode) && string.IsNullOrWhiteSpace(imp.CodigoRastreio))
            imp.CodigoRastreio = order.ShippingData.TrackingCode;
        if (!string.IsNullOrWhiteSpace(order.ShippingData?.Carrier) && string.IsNullOrWhiteSpace(imp.Transportadora))
            imp.Transportadora = order.ShippingData.Carrier;
        if (!string.IsNullOrWhiteSpace(order.ShippingData?.TrackingUrl) && string.IsNullOrWhiteSpace(imp.UrlRastreio))
            imp.UrlRastreio = order.ShippingData.TrackingUrl;

        if (!EhStatusCancelado(order.Status))
        {
            if (EhStatusDespachado(order.Status) && imp.StatusExpedicao < StatusExpedicaoMarketplace.Despachado)
            {
                imp.StatusExpedicao = StatusExpedicaoMarketplace.Despachado;
                imp.DespachadoEm ??= DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(ct);
            return;
        }

        var pedido = await _context.PedidosVenda
            .IgnoreQueryFilters()
            .Include(p => p.Itens)
            .Include(p => p.Faturamentos)
            .FirstOrDefaultAsync(p => p.Id == imp.PedidoVendaId && p.EmpresaId == empresaId, ct);

        if (pedido == null || pedido.Status == StatusPedidoVenda.Cancelado)
        {
            imp.AlertaCancelamentoPendente = false;
            imp.MotivoAlerta = null;
            await _context.SaveChangesAsync(ct);
            return;
        }

        // Regra de segurança: só cancela automaticamente se NÃO existir NENHUMA NF-e vinculada (exceto já cancelada)
        // E nenhuma parcela já recebida no financeiro.
        var notaNaoCancelada = await _context.NotasFiscais
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(n => n.EmpresaId == empresaId
                && n.PedidoVendaId == pedido.Id
                && n.Ativo
                && n.Status != StatusNotaFiscal.Cancelada)
            .OrderByDescending(n => n.Id)
            .FirstOrDefaultAsync(ct);

        if (notaNaoCancelada != null)
        {
            imp.AlertaCancelamentoPendente = true;
            imp.MotivoAlerta = $"Cancelado no canal ({order.Status}), mas possui NF-e #{notaNaoCancelada.Numero} ({notaNaoCancelada.Status}) — conferência manual necessária.";
            resultado.AlertasCancelamento++;
            await _context.SaveChangesAsync(ct);
            return;
        }

        var faturamentoAtivo = pedido.Faturamentos.FirstOrDefault(f => f.Status == StatusFaturamento.Emitido);
        if (faturamentoAtivo != null)
        {
            var contasReceber = await _context.ContasReceber
                .IgnoreQueryFilters()
                .Where(c => c.EmpresaId == empresaId && c.IdParcelamento == faturamentoAtivo.IdParcelamento)
                .ToListAsync(ct);

            if (contasReceber.Any(c => c.Status == StatusContaFinanceira.Paga || c.ValorRecebido > 0))
            {
                imp.AlertaCancelamentoPendente = true;
                imp.MotivoAlerta = $"Cancelado no canal ({order.Status}), mas possui parcela já baixada/recebida no Financeiro — conferência manual necessária.";
                resultado.AlertasCancelamento++;
                await _context.SaveChangesAsync(ct);
                return;
            }

            foreach (var conta in contasReceber)
            {
                conta.Status = StatusContaFinanceira.Cancelada;
            }

            await EstornarEstoquePedidoAsync(empresaId, pedido, $"Cancelamento automático - {order.Channel} (#{order.ExternalOrderId})", ct);

            faturamentoAtivo.Status = StatusFaturamento.Cancelado;
            faturamentoAtivo.DataCancelamento = DateTime.UtcNow;
        }

        pedido.Status = StatusPedidoVenda.Cancelado;
        pedido.DataCancelamento = DateTime.UtcNow;
        pedido.MotivoCancelamento = $"Cancelado automaticamente via marketplace {order.Channel} ({order.Status}).";
        imp.AlertaCancelamentoPendente = false;
        imp.MotivoAlerta = null;
        resultado.CanceladosAutomaticamente++;

        await _context.SaveChangesAsync(ct);
    }

    private async Task EstornarEstoquePedidoAsync(int empresaId, PedidoVenda pedido, string motivo, CancellationToken ct)
    {
        var depositoId = pedido.DepositoId ?? await ObterDepositoPadraoIdAsync(empresaId, ct);
        if (!depositoId.HasValue) return;

        foreach (var item in pedido.Itens.Where(i => i.TipoItem == TipoItemVenda.Produto && i.ProdutoId.HasValue))
        {
            var estoque = await _context.EstoqueProdutos
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ep => ep.EmpresaId == empresaId && ep.ProdutoId == item.ProdutoId!.Value && ep.DepositoId == depositoId.Value, ct);

            if (estoque != null)
            {
                estoque.Quantidade += item.Quantidade;
            }

            _context.MovimentacoesEstoque.Add(new MovimentacaoEstoque
            {
                EmpresaId = empresaId,
                ProdutoId = item.ProdutoId!.Value,
                DepositoOrigemId = depositoId.Value,
                Tipo = TipoMovimentacaoEstoque.Entrada,
                Origem = OrigemMovimentacaoEstoque.CancelamentoVenda,
                Quantidade = item.Quantidade,
                CustoUnitario = item.CustoUnitario,
                CustoTotal = Math.Round(item.Quantidade * item.CustoUnitario, 2),
                DataMovimentacao = DateTime.UtcNow,
                DocumentoOrigem = pedido.Numero,
                DocumentoOrigemId = pedido.Id,
                Observacao = motivo
            });
        }
    }

    private async Task<int> ImportarPedidoParaVendasAsync(
        int empresaId,
        MarketplaceConnectionDto? conn,
        MarketplaceOrderDto order,
        List<ProductMappingDto> mappings,
        CancellationToken ct)
    {
        PreencherTotaisDerivados(order);
        var clienteId = await ObterOuCriarClienteMarketplaceAsync(empresaId, order.BuyerData, ct);

        var ano = DateTime.UtcNow.Year;
        var prefixoPed = $"PED-{ano}-";
        var ultimoPed = await _context.PedidosVenda
            .IgnoreQueryFilters()
            .Where(p => p.EmpresaId == empresaId && p.Numero.StartsWith(prefixoPed))
            .OrderByDescending(p => p.Numero)
            .Select(p => p.Numero)
            .FirstOrDefaultAsync(ct);

        int seqPed = 1;
        if (ultimoPed != null && int.TryParse(ultimoPed.Replace(prefixoPed, ""), out var parsedPed))
            seqPed = parsedPed + 1;

        var numeroPedido = $"{prefixoPed}{seqPed:D4}";

        var depositoId = ObterDepositoIdMetadata(conn) ?? await ObterDepositoPadraoIdAsync(empresaId, ct);
        var skuPrefix = ObterSkuPrefixMetadata(conn);

        var produtosEmpresa = await _context.Produtos
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.EmpresaId == empresaId && p.Ativo)
            .Select(p => new { p.Id, p.Codigo, p.Nome, p.PrecoCusto })
            .ToListAsync(ct);

        var produtosByCodigo = produtosEmpresa
            .Where(p => !string.IsNullOrWhiteSpace(p.Codigo))
            .GroupBy(p => p.Codigo!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var produtosById = produtosEmpresa.ToDictionary(p => p.Id);

        var valorBrutoItens = order.Items.Sum(i => Math.Round((i.Quantity <= 0 ? 1 : i.Quantity) * i.UnitPrice, 2));
        var valorFrete = Math.Max(0m, order.ValorFrete);
        var valorDesconto = Math.Max(0m, order.ValorDesconto);
        var valorTotal = order.TotalAmount > 0
            ? order.TotalAmount
            : Math.Max(0m, valorBrutoItens + valorFrete - valorDesconto);

        var pedido = new PedidoVenda
        {
            EmpresaId = empresaId,
            Numero = numeroPedido,
            ClienteId = clienteId,
            DataPedido = order.PlacedAt == default ? DateTime.UtcNow : DateTime.SpecifyKind(order.PlacedAt, DateTimeKind.Utc),
            Status = StatusPedidoVenda.Faturado,
            DataAprovacao = DateTime.UtcNow,
            DepositoId = depositoId,
            ValorBruto = valorBrutoItens > 0 ? valorBrutoItens : Math.Max(0m, valorTotal - valorFrete + valorDesconto),
            ValorFrete = valorFrete,
            DescontoTipo = TipoDescontoVenda.Valor,
            DescontoGeral = valorDesconto,
            ValorDesconto = valorDesconto,
            ValorTotal = valorTotal,
            Observacao = $"Importado do marketplace {order.Channel} (Pedido #{order.ExternalOrderId} | Status: {order.Status})"
        };

        bool possuiItensSemVinculo = false;

        foreach (var item in order.Items)
        {
            var produtoEncontradoId = ResolverProdutoIdItemMarketplace(
                item,
                mappings,
                skuPrefix,
                produtosByCodigo.ToDictionary(k => k.Key, v => v.Value.Id, StringComparer.OrdinalIgnoreCase),
                produtosById.Keys);

            if (!produtoEncontradoId.HasValue)
            {
                possuiItensSemVinculo = true;
            }

            var prodInfo = produtoEncontradoId.HasValue && produtosById.TryGetValue(produtoEncontradoId.Value, out var pi)
                ? pi
                : null;

            var qtd = item.Quantity <= 0 ? 1 : item.Quantity;
            var subTotal = Math.Round(qtd * item.UnitPrice, 2);
            var skuLabel = item.LocalSku ?? item.Sku;

            pedido.Itens.Add(new PedidoVendaItem
            {
                EmpresaId = empresaId,
                TipoItem = TipoItemVenda.Produto,
                ProdutoId = produtoEncontradoId,
                Descricao = !string.IsNullOrWhiteSpace(item.Title) ? item.Title.Trim() : (prodInfo?.Nome ?? skuLabel ?? "Item Marketplace"),
                Quantidade = qtd,
                PrecoUnitario = item.UnitPrice,
                SubTotal = subTotal
            });
        }

        _context.PedidosVenda.Add(pedido);
        await _context.SaveChangesAsync(ct);

        decimal custoTotalVenda = 0m;
        if (depositoId.HasValue)
        {
            foreach (var item in pedido.Itens.Where(i => i.ProdutoId.HasValue))
            {
                var estoque = await _context.EstoqueProdutos
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ep => ep.EmpresaId == empresaId && ep.ProdutoId == item.ProdutoId!.Value && ep.DepositoId == depositoId.Value, ct);

                var prodInfo = produtosById.TryGetValue(item.ProdutoId!.Value, out var pi) ? pi : null;
                decimal custoUnitario = estoque?.CustoMedio > 0
                    ? estoque.CustoMedio
                    : (prodInfo?.PrecoCusto ?? 0m);

                item.CustoUnitario = custoUnitario;
                custoTotalVenda += Math.Round(item.Quantidade * custoUnitario, 2);

                if (estoque != null)
                {
                    // Pedido já pago na loja: permite saldo negativo para nunca travar a operação.
                    estoque.Quantidade -= item.Quantidade;
                }
                else
                {
                    _context.EstoqueProdutos.Add(new EstoqueProduto
                    {
                        EmpresaId = empresaId,
                        ProdutoId = item.ProdutoId!.Value,
                        DepositoId = depositoId.Value,
                        Quantidade = -item.Quantidade,
                        CustoMedio = custoUnitario,
                        Ativo = true
                    });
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

        // Faturamento oficial vinculado ao PedidoVenda e ContaReceber (permite estorno seguro no cancelamento).
        var prefixoFat = $"FAT-{ano}-";
        var ultimoFat = await _context.Faturamentos
            .IgnoreQueryFilters()
            .Where(f => f.EmpresaId == empresaId && f.Numero.StartsWith(prefixoFat))
            .OrderByDescending(f => f.Numero)
            .Select(f => f.Numero)
            .FirstOrDefaultAsync(ct);

        int seqFat = 1;
        if (ultimoFat != null && int.TryParse(ultimoFat.Replace(prefixoFat, ""), out var parsedFat))
            seqFat = parsedFat + 1;

        var numeroFat = $"{prefixoFat}{seqFat:D4}";
        var idParcelamento = Guid.NewGuid();

        _context.Faturamentos.Add(new Faturamento
        {
            EmpresaId = empresaId,
            Numero = numeroFat,
            PedidoVendaId = pedido.Id,
            DataFaturamento = DateTime.UtcNow,
            Status = StatusFaturamento.Emitido,
            ValorTotal = pedido.ValorTotal,
            CustoTotal = custoTotalVenda,
            IdParcelamento = idParcelamento
        });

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
                IdParcelamento = idParcelamento,
                Observacoes = $"Faturamento {numeroFat} — importação automática {order.Channel} (Pedido #{order.ExternalOrderId})."
            });
        }

        var existingInvoice = order.ShippingData?.Invoices?.FirstOrDefault();

        _context.PedidosMarketplaceImportados.Add(new PedidoMarketplaceImportado
        {
            EmpresaId = empresaId,
            ConnectionId = order.ConnectionId,
            Channel = order.Channel,
            ExternalOrderId = order.ExternalOrderId,
            PedidoVendaId = pedido.Id,
            ImportadoEm = DateTime.UtcNow,
            StatusCanal = order.Status,
            ExternalInvoiceId = existingInvoice?.ExternalInvoiceId,
            NotaFiscalEnviadaEm = existingInvoice != null ? DateTime.UtcNow : null,
            CodigoRastreio = order.ShippingData?.TrackingCode,
            Transportadora = order.ShippingData?.Carrier,
            UrlRastreio = order.ShippingData?.TrackingUrl,
            PossuiItensSemVinculo = possuiItensSemVinculo
        });

        await _context.SaveChangesAsync(ct);
        return pedido.Id;
    }

    private async Task<int> ObterOuCriarClienteMarketplaceAsync(
        int empresaId,
        MarketplaceOrderBuyerDto? buyer,
        CancellationToken ct)
    {
        var docLimpo = ApenasDigitos(buyer?.Document);
        Cliente? cliente = null;

        if (!string.IsNullOrWhiteSpace(docLimpo))
        {
            cliente = await _context.Clientes
                .IgnoreQueryFilters()
                .Include(c => c.Enderecos)
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.CpfCnpj == docLimpo && c.Ativo, ct);
        }

        var nome = !string.IsNullOrWhiteSpace(buyer?.CompanyName) && docLimpo.Length > 11
            ? buyer.CompanyName.Trim()
            : (string.IsNullOrWhiteSpace(buyer?.Name) ? "Consumidor Marketplace" : buyer.Name.Trim());

        if (cliente == null && string.IsNullOrWhiteSpace(docLimpo))
        {
            cliente = await _context.Clientes
                .IgnoreQueryFilters()
                .Include(c => c.Enderecos)
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Nome == nome && c.Ativo, ct);
        }

        if (cliente == null)
        {
            var docFinal = string.IsNullOrWhiteSpace(docLimpo) ? $"MKT{Guid.NewGuid():N}"[..14] : docLimpo;
            cliente = new Cliente
            {
                EmpresaId = empresaId,
                Nome = nome,
                NomeFantasia = !string.IsNullOrWhiteSpace(buyer?.CompanyName) ? buyer.Name?.Trim() : null,
                TipoPessoa = docFinal.Length > 11 ? TipoPessoa.Juridica : TipoPessoa.Fisica,
                CpfCnpj = docFinal,
                InscricaoEstadual = string.IsNullOrWhiteSpace(buyer?.Ie) ? null : buyer.Ie.Trim(),
                Email = string.IsNullOrWhiteSpace(buyer?.Email) ? null : buyer.Email.Trim(),
                Telefone = string.IsNullOrWhiteSpace(buyer?.Phone) ? null : buyer.Phone.Trim(),
                Observacoes = "Cadastrado automaticamente via integração de Marketplace"
            };
            _context.Clientes.Add(cliente);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(cliente.Email) && !string.IsNullOrWhiteSpace(buyer?.Email))
                cliente.Email = buyer.Email.Trim();
            if (string.IsNullOrWhiteSpace(cliente.Telefone) && !string.IsNullOrWhiteSpace(buyer?.Phone))
                cliente.Telefone = buyer.Phone.Trim();
            if (string.IsNullOrWhiteSpace(cliente.InscricaoEstadual) && !string.IsNullOrWhiteSpace(buyer?.Ie))
                cliente.InscricaoEstadual = buyer.Ie.Trim();
        }

        if (buyer?.Address != null && (!string.IsNullOrWhiteSpace(buyer.Address.Street) || !string.IsNullOrWhiteSpace(buyer.Address.ZipCode)))
        {
            var addr = buyer.Address;
            var cepLimpo = ApenasDigitos(addr.ZipCode);
            var endPrincipal = cliente.Enderecos.FirstOrDefault(e => e.Principal) ?? cliente.Enderecos.FirstOrDefault();

            int? ibge = null;
            if (!string.IsNullOrWhiteSpace(cepLimpo) || (!string.IsNullOrWhiteSpace(addr.City) && !string.IsNullOrWhiteSpace(addr.State)))
            {
                try
                {
                    ibge = await _cepService.BuscarCodigoIbgeAsync(cepLimpo, addr.City, addr.State, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Não foi possível obter código IBGE para CEP {Cep} na importação de pedido.", cepLimpo);
                }
            }

            if (endPrincipal == null)
            {
                cliente.Enderecos.Add(new Endereco
                {
                    Logradouro = addr.Street?.Trim() ?? string.Empty,
                    Numero = string.IsNullOrWhiteSpace(addr.Number) ? "S/N" : addr.Number.Trim(),
                    Complemento = string.IsNullOrWhiteSpace(addr.Complement) ? null : addr.Complement.Trim(),
                    Bairro = string.IsNullOrWhiteSpace(addr.Neighborhood) ? null : addr.Neighborhood.Trim(),
                    Cidade = addr.City?.Trim() ?? string.Empty,
                    Uf = (addr.State?.Trim() ?? string.Empty).ToUpperInvariant(),
                    Cep = cepLimpo,
                    CodigoIbge = ibge,
                    Principal = true,
                    Ativo = true
                });
            }
            else
            {
                if (string.IsNullOrWhiteSpace(endPrincipal.Logradouro) && !string.IsNullOrWhiteSpace(addr.Street))
                    endPrincipal.Logradouro = addr.Street.Trim();
                if (string.IsNullOrWhiteSpace(endPrincipal.Numero) && !string.IsNullOrWhiteSpace(addr.Number))
                    endPrincipal.Numero = addr.Number.Trim();
                if (string.IsNullOrWhiteSpace(endPrincipal.Bairro) && !string.IsNullOrWhiteSpace(addr.Neighborhood))
                    endPrincipal.Bairro = addr.Neighborhood.Trim();
                if (string.IsNullOrWhiteSpace(endPrincipal.Cidade) && !string.IsNullOrWhiteSpace(addr.City))
                    endPrincipal.Cidade = addr.City.Trim();
                if (string.IsNullOrWhiteSpace(endPrincipal.Uf) && !string.IsNullOrWhiteSpace(addr.State))
                    endPrincipal.Uf = addr.State.Trim().ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(endPrincipal.Cep) && !string.IsNullOrWhiteSpace(cepLimpo))
                    endPrincipal.Cep = cepLimpo;
                if (!endPrincipal.CodigoIbge.HasValue && ibge.HasValue)
                    endPrincipal.CodigoIbge = ibge;
            }
        }

        await _context.SaveChangesAsync(ct);
        return cliente.Id;
    }

    private async Task<int?> ObterDepositoPadraoIdAsync(int empresaId, CancellationToken ct)
    {
        return await _context.Depositos
            .IgnoreQueryFilters()
            .Where(d => d.EmpresaId == empresaId && d.Ativo)
            .OrderByDescending(d => d.Padrao)
            .ThenBy(d => d.Id)
            .Select(d => (int?)d.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static int? ResolverProdutoIdItemMarketplace(
        MarketplaceOrderItemDto item,
        List<ProductMappingDto> mappings,
        string? skuPrefix,
        Dictionary<string, int> produtosByCodigo,
        ICollection<int> validProdutoIds)
    {
        // 1. Tenta ProductMapping por externalItemId + externalVariationId (ou somente externalItemId)
        if (!string.IsNullOrWhiteSpace(item.ExternalItemId))
        {
            var variationId = item.ExternalVariationId?.Trim() ?? string.Empty;
            var mapMatch = mappings.FirstOrDefault(m =>
                string.Equals(m.ExternalItemId, item.ExternalItemId.Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.ExternalVariationId ?? string.Empty, variationId, StringComparison.OrdinalIgnoreCase))
                ?? mappings.FirstOrDefault(m =>
                    string.Equals(m.ExternalItemId, item.ExternalItemId.Trim(), StringComparison.OrdinalIgnoreCase));

            if (mapMatch != null && !string.IsNullOrWhiteSpace(mapMatch.LocalSku))
            {
                var foundFromMap = BuscarProdutoIdPorSku(mapMatch.LocalSku, skuPrefix, produtosByCodigo, validProdutoIds);
                if (foundFromMap.HasValue) return foundFromMap;
            }
        }

        // 2. Fallback direto por LocalSku / Sku
        var rawSku = item.LocalSku ?? item.Sku;
        return BuscarProdutoIdPorSku(rawSku, skuPrefix, produtosByCodigo, validProdutoIds);
    }

    private static int? BuscarProdutoIdPorSku(
        string? rawSku,
        string? skuPrefix,
        Dictionary<string, int> produtosByCodigo,
        ICollection<int> validProdutoIds)
    {
        if (string.IsNullOrWhiteSpace(rawSku)) return null;
        var sku = rawSku.Trim();

        if (produtosByCodigo.TryGetValue(sku, out var exactId))
            return exactId;

        if (!string.IsNullOrWhiteSpace(skuPrefix) && sku.StartsWith(skuPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var semPrefixo = sku[skuPrefix.Length..].Trim();
            if (!string.IsNullOrWhiteSpace(semPrefixo) && produtosByCodigo.TryGetValue(semPrefixo, out var noPrefixId))
                return noPrefixId;
            sku = semPrefixo;
        }

        if (sku.StartsWith("ERP-", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(sku[4..], out var parsedId)
            && validProdutoIds.Contains(parsedId))
        {
            return parsedId;
        }

        return null;
    }

    private static void PreencherTotaisDerivados(MarketplaceOrderDto order)
    {
        var frete = order.ShippingData?.ShippingAmount ?? 0m;
        var desconto = order.ShippingData?.DiscountAmount ?? 0m;
        var subtotal = order.ShippingData?.SubtotalAmount
            ?? order.Items.Sum(i => Math.Round((i.Quantity <= 0 ? 1 : i.Quantity) * i.UnitPrice, 2));

        order.ValorFrete = Math.Max(0m, frete);
        order.ValorDesconto = Math.Max(0m, desconto);
        order.SubtotalProdutos = Math.Max(0m, subtotal);
    }

    private static string NormalizarTextoStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var normalized = value.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    private static bool EhStatusPago(string? status, MarketplaceConnectionDto? conn)
    {
        var normalized = NormalizarTextoStatus(status);
        if (string.IsNullOrEmpty(normalized)) return false;

        var configurados = ObterTrayStatusPagosMetadata(conn);
        IEnumerable<string> lista = configurados.Count > 0 ? configurados : DefaultTrayStatusPagos;
        return lista.Any(s => NormalizarTextoStatus(s) == normalized);
    }

    private static bool EhStatusCancelado(string? status)
    {
        var normalized = NormalizarTextoStatus(status);
        return normalized.Contains("CANCELAD");
    }

    private static bool EhStatusDespachado(string? status)
    {
        var normalized = NormalizarTextoStatus(status);
        if (string.IsNullOrEmpty(normalized) || normalized.Contains("CANCELAD"))
            return false;

        return normalized.Contains("ENVIAD")
            || normalized.Contains("ENTREGU")
            || normalized.Contains("SHIPPED")
            || normalized.Contains("DELIVERED")
            || normalized.Contains("TRANSIT")
            || normalized.Contains("CONCLUID");
    }

    private static List<string> ObterTrayStatusPagosMetadata(MarketplaceConnectionDto? conn)
    {
        var result = new List<string>();
        if (conn?.Metadata == null || !conn.Metadata.TryGetValue("trayStatusPagos", out var elem)) return result;
        if (elem.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in elem.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var s = item.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(s)) result.Add(s);
            }
        }
        return result;
    }

    private static string? ObterSkuPrefixMetadata(MarketplaceConnectionDto? conn)
    {
        if (conn?.Metadata == null || !conn.Metadata.TryGetValue("skuPrefix", out var elem)) return null;
        if (elem.ValueKind == JsonValueKind.String)
        {
            var s = elem.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        return null;
    }

    private static string ApenasDigitos(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return new string(value.Where(char.IsDigit).ToArray());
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
