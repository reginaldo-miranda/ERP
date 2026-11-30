using System.Text.Json;
using System.Text.Json.Serialization;
using ERP.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace ERP.Infrastructure.Services;

/// <summary>
/// Implementação do ICepService usando a API pública ViaCEP (https://viacep.com.br).
/// </summary>
public class ViaCepService : ICepService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ViaCepService> _logger;

    public ViaCepService(HttpClient httpClient, ILogger<ViaCepService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<EnderecoViaCepDto?> BuscarPorCepAsync(string cep, CancellationToken cancellationToken = default)
    {
        var cepLimpo = new string(cep.Where(char.IsDigit).ToArray());
        if (cepLimpo.Length != 8) return null;

        try
        {
            var url = $"https://viacep.com.br/ws/{cepLimpo}/json/";
            var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var resultado = JsonSerializer.Deserialize<ViaCepResponse>(content, options);

            if (resultado?.Erro == true) return null;

            return new EnderecoViaCepDto
            {
                Logradouro = resultado?.Logradouro ?? string.Empty,
                Complemento = resultado?.Complemento ?? string.Empty,
                Bairro = resultado?.Bairro ?? string.Empty,
                Localidade = resultado?.Localidade ?? string.Empty,
                Uf = resultado?.Uf ?? string.Empty,
                Ibge = resultado?.Ibge ?? string.Empty
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao consultar CEP {Cep} no ViaCEP.", cep);
            return null;
        }
    }

    public async Task<int?> BuscarCodigoIbgeAsync(string? cep, string? cidade, string? uf, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(cep))
        {
            var viaCep = await BuscarPorCepAsync(cep, cancellationToken);
            if (viaCep != null && int.TryParse(viaCep.Ibge, out int ibgeFromCep) && ibgeFromCep > 0)
            {
                return ibgeFromCep;
            }
        }

        if (!string.IsNullOrWhiteSpace(cidade) && !string.IsNullOrWhiteSpace(uf))
        {
            try
            {
                var ufLimpo = Uri.EscapeDataString(uf.Trim().ToUpperInvariant());
                var cidadeLimpa = Uri.EscapeDataString(cidade.Trim());
                var url = $"https://viacep.com.br/ws/{ufLimpo}/{cidadeLimpa}/Centro/json/";
                var response = await _httpClient.GetAsync(url, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync(cancellationToken);
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var lista = JsonSerializer.Deserialize<List<ViaCepResponse>>(content, options);
                    var primeiro = lista?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Ibge));
                    if (primeiro != null && int.TryParse(primeiro.Ibge, out int ibgeFromCidade) && ibgeFromCidade > 0)
                    {
                        return ibgeFromCidade;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Erro ao consultar código IBGE por cidade/UF ({Cidade}/{Uf}) no ViaCEP.", cidade, uf);
            }
        }

        return null;
    }

    private class ViaCepResponse
    {
        public string? Logradouro { get; set; }
        public string? Complemento { get; set; }
        public string? Bairro { get; set; }
        public string? Localidade { get; set; }
        public string? Uf { get; set; }
        public string? Ibge { get; set; }

        [JsonPropertyName("erro")]
        public bool? Erro { get; set; }
    }
}
