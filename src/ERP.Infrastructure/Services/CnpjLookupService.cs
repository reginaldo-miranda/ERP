using System.Net.Http.Json;
using System.Text.Json.Serialization;
using ERP.Application.Common.Interfaces;

namespace ERP.Infrastructure.Services;

/// <summary>
/// Consulta dados cadastrais de CNPJ via BrasilAPI com fallback para ReceitaWS.
/// </summary>
public class CnpjLookupService : ICnpjService
{
    private readonly HttpClient _httpClient;

    public CnpjLookupService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CnpjConsultaDto?> ConsultarCnpjAsync(string cnpj, CancellationToken cancellationToken = default)
    {
        var cnpjLimpo = new string((cnpj ?? string.Empty).Where(char.IsDigit).ToArray());
        if (cnpjLimpo.Length != 14) return null;

        var resultado = await TryBrasilApiAsync(cnpjLimpo, cancellationToken)
                        ?? await TryReceitaWsAsync(cnpjLimpo, cancellationToken);

        if (resultado != null && string.IsNullOrWhiteSpace(resultado.InscricaoEstadual))
        {
            resultado.InscricaoEstadual = await TryBuscarInscricaoEstadualCnpjWsAsync(cnpjLimpo, resultado.Uf, cancellationToken);
        }

        return resultado;
    }

    private async Task<string?> TryBuscarInscricaoEstadualCnpjWsAsync(string cnpj, string? uf, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var resp = await _httpClient.GetFromJsonAsync<CnpjWsResponse>(
                $"https://publica.cnpj.ws/cnpj/{cnpj}", cts.Token);

            var ies = resp?.Estabelecimento?.InscricoesEstaduais;
            if (ies == null || ies.Count == 0) return null;

            var ativaMesmaUf = !string.IsNullOrWhiteSpace(uf)
                ? ies.FirstOrDefault(i => i.Ativo && string.Equals(i.Estado?.Sigla, uf.Trim(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(i.InscricaoEstadual))
                : null;

            var selecionada = ativaMesmaUf
                ?? ies.FirstOrDefault(i => i.Ativo && !string.IsNullOrWhiteSpace(i.InscricaoEstadual))
                ?? ies.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.InscricaoEstadual));

            return selecionada?.InscricaoEstadual?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private async Task<CnpjConsultaDto?> TryBrasilApiAsync(string cnpj, CancellationToken ct)
    {
        try
        {
            var resp = await _httpClient.GetFromJsonAsync<BrasilApiResponse>(
                $"https://brasilapi.com.br/api/cnpj/v1/{cnpj}", ct);

            if (resp == null || string.IsNullOrWhiteSpace(resp.RazaoSocial))
                return null;

            return new CnpjConsultaDto
            {
                Cnpj = cnpj,
                RazaoSocial = resp.RazaoSocial.Trim(),
                NomeFantasia = string.IsNullOrWhiteSpace(resp.NomeFantasia) ? null : resp.NomeFantasia.Trim(),
                Email = string.IsNullOrWhiteSpace(resp.Email) ? null : resp.Email.Trim(),
                Telefone = string.IsNullOrWhiteSpace(resp.DddTelefone1) ? null : resp.DddTelefone1.Trim(),
                Cep = OnlyDigits(resp.Cep),
                Logradouro = resp.Logradouro?.Trim(),
                Numero = resp.Numero?.Trim(),
                Complemento = string.IsNullOrWhiteSpace(resp.Complemento) ? null : resp.Complemento.Trim(),
                Bairro = resp.Bairro?.Trim(),
                Cidade = resp.Municipio?.Trim(),
                Uf = resp.Uf?.Trim()
            };
        }
        catch
        {
            return null;
        }
    }

    private async Task<CnpjConsultaDto?> TryReceitaWsAsync(string cnpj, CancellationToken ct)
    {
        try
        {
            var resp = await _httpClient.GetFromJsonAsync<ReceitaWsResponse>(
                $"https://receitaws.com.br/v1/cnpj/{cnpj}", ct);

            if (resp == null || string.Equals(resp.Status, "ERROR", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(resp.Nome))
                return null;

            return new CnpjConsultaDto
            {
                Cnpj = cnpj,
                RazaoSocial = resp.Nome.Trim(),
                NomeFantasia = string.IsNullOrWhiteSpace(resp.Fantasia) ? null : resp.Fantasia.Trim(),
                Email = string.IsNullOrWhiteSpace(resp.Email) ? null : resp.Email.Trim(),
                Telefone = string.IsNullOrWhiteSpace(resp.Telefone) ? null : resp.Telefone.Trim(),
                Cep = OnlyDigits(resp.Cep),
                Logradouro = resp.Logradouro?.Trim(),
                Numero = resp.Numero?.Trim(),
                Complemento = string.IsNullOrWhiteSpace(resp.Complemento) ? null : resp.Complemento.Trim(),
                Bairro = resp.Bairro?.Trim(),
                Cidade = resp.Municipio?.Trim(),
                Uf = resp.Uf?.Trim()
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? OnlyDigits(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        return string.IsNullOrEmpty(digits) ? null : digits;
    }

    private sealed class BrasilApiResponse
    {
        [JsonPropertyName("razao_social")] public string? RazaoSocial { get; set; }
        [JsonPropertyName("nome_fantasia")] public string? NomeFantasia { get; set; }
        [JsonPropertyName("email")] public string? Email { get; set; }
        [JsonPropertyName("ddd_telefone_1")] public string? DddTelefone1 { get; set; }
        [JsonPropertyName("cep")] public string? Cep { get; set; }
        [JsonPropertyName("logradouro")] public string? Logradouro { get; set; }
        [JsonPropertyName("numero")] public string? Numero { get; set; }
        [JsonPropertyName("complemento")] public string? Complemento { get; set; }
        [JsonPropertyName("bairro")] public string? Bairro { get; set; }
        [JsonPropertyName("municipio")] public string? Municipio { get; set; }
        [JsonPropertyName("uf")] public string? Uf { get; set; }
    }

    private sealed class ReceitaWsResponse
    {
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("nome")] public string? Nome { get; set; }
        [JsonPropertyName("fantasia")] public string? Fantasia { get; set; }
        [JsonPropertyName("email")] public string? Email { get; set; }
        [JsonPropertyName("telefone")] public string? Telefone { get; set; }
        [JsonPropertyName("cep")] public string? Cep { get; set; }
        [JsonPropertyName("logradouro")] public string? Logradouro { get; set; }
        [JsonPropertyName("numero")] public string? Numero { get; set; }
        [JsonPropertyName("complemento")] public string? Complemento { get; set; }
        [JsonPropertyName("bairro")] public string? Bairro { get; set; }
        [JsonPropertyName("municipio")] public string? Municipio { get; set; }
        [JsonPropertyName("uf")] public string? Uf { get; set; }
    }

    private sealed class CnpjWsResponse
    {
        [JsonPropertyName("estabelecimento")] public CnpjWsEstabelecimento? Estabelecimento { get; set; }
    }

    private sealed class CnpjWsEstabelecimento
    {
        [JsonPropertyName("inscricoes_estaduais")] public List<CnpjWsInscricaoEstadual>? InscricoesEstaduais { get; set; }
    }

    private sealed class CnpjWsInscricaoEstadual
    {
        [JsonPropertyName("inscricao_estadual")] public string? InscricaoEstadual { get; set; }
        [JsonPropertyName("ativo")] public bool Ativo { get; set; }
        [JsonPropertyName("estado")] public CnpjWsEstado? Estado { get; set; }
    }

    private sealed class CnpjWsEstado
    {
        [JsonPropertyName("sigla")] public string? Sigla { get; set; }
    }
}
