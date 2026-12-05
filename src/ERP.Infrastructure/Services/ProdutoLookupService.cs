using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ERP.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ERP.Infrastructure.Services;

public class ProdutoLookupService : IProdutoLookupService
{
    private readonly HttpClient _httpClient;
    private readonly IApplicationDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ProdutoLookupService> _logger;

    public ProdutoLookupService(
        HttpClient httpClient,
        IApplicationDbContext context,
        IConfiguration configuration,
        ILogger<ProdutoLookupService> logger)
    {
        _httpClient = httpClient;
        _context = context;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<List<NcmBuscaDto>> BuscarNcmPorNomeAsync(string termo, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(termo))
            return new List<NcmBuscaDto>();

        var clean = termo.Trim();
        var resultados = new List<NcmBuscaDto>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Busca local no catálogo NCMs do ERP
        try
        {
            var locais = await _context.Ncms
                .AsNoTracking()
                .Where(n => n.Ativo && (EF.Functions.ILike(n.Descricao, $"%{clean}%") || EF.Functions.ILike(n.Codigo, $"%{clean}%")))
                .OrderBy(n => n.Codigo)
                .Take(10)
                .ToListAsync(cancellationToken);

            foreach (var n in locais)
            {
                var cod = n.Codigo.Replace(".", "").Trim();
                if (vistos.Add(cod))
                {
                    resultados.Add(new NcmBuscaDto { Codigo = cod, Descricao = n.Descricao, Fonte = "Catálogo ERP" });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao buscar NCM local para '{Termo}'.", clean);
        }

        // 2. Busca inteligente na BrasilAPI (pública e gratuita) por palavras-chave e sinônimos TIPI
        try
        {
            var termosBusca = ExpandirTermosNcm(clean);
            var pontuacoes = new Dictionary<string, (NcmBuscaDto Dto, int Score)>(StringComparer.OrdinalIgnoreCase);

            var tasks = termosBusca.Select(async t =>
            {
                try
                {
                    var url = $"https://brasilapi.com.br/api/ncm/v1?search={Uri.EscapeDataString(t)}";
                    return await _httpClient.GetFromJsonAsync<List<BrasilApiNcmItem>>(url, cancellationToken) ?? new List<BrasilApiNcmItem>();
                }
                catch
                {
                    return new List<BrasilApiNcmItem>();
                }
            });

            var respostas = await Task.WhenAll(tasks);
            var palavrasOriginais = ExtrairPalavras(clean);

            foreach (var lista in respostas)
            {
                foreach (var item in lista.Take(30))
                {
                    var cod = (item.Codigo ?? string.Empty).Replace(".", "").Trim();
                    if (string.IsNullOrWhiteSpace(cod) || cod.Length < 8) continue;

                    var desc = item.Descricao ?? string.Empty;
                    int score = 1 + palavrasOriginais.Count(p => desc.Contains(p, StringComparison.OrdinalIgnoreCase));
                    if (desc.Contains("cães ou gatos", StringComparison.OrdinalIgnoreCase)) score += 3;

                    if (pontuacoes.TryGetValue(cod, out var existing))
                    {
                        pontuacoes[cod] = (existing.Dto, Math.Max(existing.Score, score) + 1);
                    }
                    else
                    {
                        pontuacoes[cod] = (new NcmBuscaDto { Codigo = cod, Descricao = desc, Fonte = "BrasilAPI" }, score);
                    }
                }
            }

            foreach (var entry in pontuacoes.Values.OrderByDescending(x => x.Score).ThenBy(x => x.Dto.Codigo))
            {
                if (vistos.Add(entry.Dto.Codigo))
                {
                    resultados.Add(entry.Dto);
                }
                if (resultados.Count >= 15) break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao buscar NCM na BrasilAPI para '{Termo}'.", clean);
        }

        return resultados;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "de", "da", "do", "das", "dos", "para", "com", "sem", "em", "e", "ou", "a", "o", "as", "os", "kg", "g", "mg", "ml", "l", "un"
    };

    private static readonly Dictionary<string, string[]> SinonimosTipi = new(StringComparer.OrdinalIgnoreCase)
    {
        ["racao"] = new[] { "cães ou gatos", "alimentos" },
        ["ração"] = new[] { "cães ou gatos", "alimentos" },
        ["gato"] = new[] { "gatos" },
        ["cachorro"] = new[] { "cães" },
        ["cao"] = new[] { "cães" },
        ["cão"] = new[] { "cães" },
        ["petisco"] = new[] { "cães ou gatos", "bolachas" },
        ["bifinho"] = new[] { "cães ou gatos" },
        ["shampoo"] = new[] { "xampus" },
        ["xampu"] = new[] { "xampus" },
        ["condicionador"] = new[] { "preparações capilares" },
        ["coleira"] = new[] { "seleiro", "animais" },
        ["guia"] = new[] { "seleiro", "animais" },
        ["antipulga"] = new[] { "inseticidas", "medicamentos" },
        ["antipulgas"] = new[] { "inseticidas", "medicamentos" },
        ["vermifugo"] = new[] { "medicamentos" },
        ["vermífugo"] = new[] { "medicamentos" },
        ["vacina"] = new[] { "vacinas" },
        ["areia"] = new[] { "bentonita", "areias" },
        ["brinquedo"] = new[] { "brinquedos" }
    };

    private static List<string> ExtrairPalavras(string texto) =>
        texto.Split(new[] { ' ', '-', '/', ',', '.' }, StringSplitOptions.RemoveEmptyEntries)
             .Where(p => p.Length >= 3 && !StopWords.Contains(p) && !p.All(char.IsDigit))
             .Distinct(StringComparer.OrdinalIgnoreCase)
             .ToList();

    private static List<string> ExpandirTermosNcm(string texto)
    {
        var termos = new List<string>();
        var palavras = ExtrairPalavras(texto);

        foreach (var p in palavras)
        {
            if (SinonimosTipi.TryGetValue(p, out var syns))
            {
                foreach (var s in syns)
                    if (!termos.Contains(s, StringComparer.OrdinalIgnoreCase)) termos.Add(s);
            }
            if (!termos.Contains(p, StringComparer.OrdinalIgnoreCase))
                termos.Add(p);
        }

        if (termos.Count == 0)
            termos.Add(texto);

        return termos.Take(5).ToList();
    }

    public async Task<ProdutoEanLookupDto?> BuscarProdutoPorEanAsync(string ean, CancellationToken cancellationToken = default)
    {
        var digits = string.IsNullOrWhiteSpace(ean) ? string.Empty : new string(ean.Where(char.IsDigit).ToArray());
        if (digits.Length < 8 || digits.Length > 14)
            return null;

        // 1. Cosmos Bluesoft (se token configurado)
        var cosmosToken = _configuration["Cosmos:ApiToken"];
        if (!string.IsNullOrWhiteSpace(cosmosToken))
        {
            var cosmos = await TryCosmosAsync(digits, cosmosToken, cancellationToken);
            if (cosmos != null) return cosmos;
        }

        // 2. Open Pet Food Facts (gratuito, ideal para rações e petiscos)
        var petFood = await TryOpenFoodFactsAsync(
            $"https://world.openpetfoodfacts.org/api/v2/product/{digits}.json",
            digits,
            "OpenPetFoodFacts",
            cancellationToken);
        if (petFood != null) return petFood;

        // 3. Open Food Facts (gratuito, produtos gerais)
        var off = await TryOpenFoodFactsAsync(
            $"https://world.openfoodfacts.org/api/v2/product/{digits}.json",
            digits,
            "OpenFoodFacts",
            cancellationToken);
        if (off != null) return off;

        // 4. Fallback Web: busca "{ean} codigo ean" em pt-BR
        return await TryWebEanFallbackAsync(digits, cancellationToken);
    }

    private async Task<ProdutoEanLookupDto?> TryCosmosAsync(string ean, string token, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.cosmos.bluesoft.com.br/gtins/{ean}.json");
            req.Headers.Add("X-Cosmos-Token", token);
            req.Headers.UserAgent.ParseAdd("ERP-Pet/1.0");

            using var res = await _httpClient.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;

            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            var nome = root.TryGetProperty("description", out var d) ? d.GetString() : null;
            if (string.IsNullOrWhiteSpace(nome)) return null;

            string? ncm = null;
            if (root.TryGetProperty("ncm", out var ncmObj) && ncmObj.ValueKind == JsonValueKind.Object && ncmObj.TryGetProperty("code", out var ncmCode))
                ncm = ncmCode.GetString();

            string? cest = null;
            if (root.TryGetProperty("cest", out var cestObj) && cestObj.ValueKind == JsonValueKind.Object && cestObj.TryGetProperty("code", out var cestCode))
                cest = cestCode.GetString();

            string? marca = null;
            if (root.TryGetProperty("brand", out var brandObj) && brandObj.ValueKind == JsonValueKind.Object && brandObj.TryGetProperty("name", out var brandName))
                marca = brandName.GetString();

            var img = root.TryGetProperty("thumbnail", out var th) ? th.GetString() : null;

            return new ProdutoEanLookupDto
            {
                Ean = ean,
                Nome = nome.Trim(),
                Marca = marca,
                Descricao = nome.Trim(),
                Ncm = ncm?.Replace(".", "").Trim(),
                Cest = cest?.Replace(".", "").Trim(),
                ImagemUrl = img,
                Fonte = "Cosmos"
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao consultar EAN {Ean} na Cosmos.", ean);
            return null;
        }
    }

    private async Task<ProdutoEanLookupDto?> TryOpenFoodFactsAsync(string url, string ean, string fonte, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("ERP-Pet/1.0 (contato@erp-pet.local)");

            using var res = await _httpClient.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;

            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            if (!root.TryGetProperty("status", out var st) || st.GetInt32() != 1)
                return null;

            if (!root.TryGetProperty("product", out var prod))
                return null;

            string? nome = GetFirstNonEmpty(prod, "product_name_pt", "product_name", "generic_name_pt", "generic_name");
            if (string.IsNullOrWhiteSpace(nome))
                return null;

            string? marca = GetFirstNonEmpty(prod, "brands");
            string? img = GetFirstNonEmpty(prod, "image_front_url", "image_url");
            string? desc = GetFirstNonEmpty(prod, "generic_name_pt", "generic_name", "ingredients_text_pt");

            return new ProdutoEanLookupDto
            {
                Ean = ean,
                Nome = string.IsNullOrWhiteSpace(marca) || nome.Contains(marca, StringComparison.OrdinalIgnoreCase)
                    ? nome.Trim()
                    : $"{nome.Trim()} - {marca.Trim()}",
                Marca = marca,
                Descricao = desc ?? nome.Trim(),
                ImagemUrl = img,
                Fonte = fonte
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao consultar EAN {Ean} em {Fonte}.", ean, fonte);
            return null;
        }
    }

    private async Task<ProdutoEanLookupDto?> TryWebEanFallbackAsync(string ean, CancellationToken ct)
    {
        try
        {
            var query = $"{ean} codigo ean";
            var url = $"https://www.bing.com/search?q={Uri.EscapeDataString(query)}&mkt=pt-BR&setLang=pt-BR&cc=BR";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            req.Headers.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9");

            using var res = await _httpClient.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;

            var html = await res.Content.ReadAsStringAsync(ct);
            var matches = Regex.Matches(html, @"<li[^>]*class=""b_algo""[^>]*>.*?<h2[^>]*><a[^>]*>(.*?)</a></h2>(.*?)</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

            foreach (Match m in matches)
            {
                var rawTitle = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<.*?>", " ")).Trim();
                rawTitle = Regex.Replace(rawTitle, @"\s+", " ");
                if (string.IsNullOrWhiteSpace(rawTitle) || rawTitle.Length < 5) continue;

                // Remove sufixos comuns de marketplaces/sites
                var cleanTitle = Regex.Split(rawTitle, @"\s+[\|\-–]\s+(Mercado Livre|Amazon|Cobasi|Petz|Petlove|Shopee|Magalu|Magazine Luiza|Americanas|Bluesoft Cosmos|Cosmos).*$", RegexOptions.IgnoreCase)[0].Trim();
                cleanTitle = Regex.Replace(cleanTitle, $@"\b{Regex.Escape(ean)}\b", "").Trim(' ', '-', '|', ':', ',');
                if (string.IsNullOrWhiteSpace(cleanTitle) || cleanTitle.Length < 4) continue;

                var bodyText = WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<.*?>", " "));
                string? ncm = null;
                var ncmMatch = Regex.Match(bodyText, @"\bNCM[:\s]*(\d{4}\.?\d{2}\.?\d{2})\b", RegexOptions.IgnoreCase);
                if (ncmMatch.Success)
                {
                    ncm = ncmMatch.Groups[1].Value.Replace(".", "");
                }

                return new ProdutoEanLookupDto
                {
                    Ean = ean,
                    Nome = cleanTitle,
                    Descricao = cleanTitle,
                    Ncm = ncm,
                    Fonte = "Busca Web (EAN)"
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro no fallback web para EAN {Ean}.", ean);
        }

        return null;
    }

    private static string? GetFirstNonEmpty(JsonElement el, params string[] props)
    {
        foreach (var p in props)
        {
            if (el.TryGetProperty(p, out var val) && val.ValueKind == JsonValueKind.String)
            {
                var s = val.GetString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        return null;
    }

    private sealed class BrasilApiNcmItem
    {
        [JsonPropertyName("codigo")]
        public string? Codigo { get; set; }

        [JsonPropertyName("descricao")]
        public string? Descricao { get; set; }
    }
}
