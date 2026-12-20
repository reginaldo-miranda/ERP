using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ERP.Application.Common.Interfaces;
using ERP.Application.Fiscal.Common;
using ERP.Domain.Core.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Infrastructure.Services.Fiscal;

/// <summary>
/// Implementação best-effort de IApiNfeSyncService: envia dados da empresa,
/// regime/CSC/numeração e certificado A1 (.pfx) para a api_nfe sem bloquear
/// o salvamento local caso o microsserviço esteja offline.
/// </summary>
public class ApiNfeSyncService : IApiNfeSyncService
{
    private readonly HttpClient _httpClient;
    private readonly IApplicationDbContext _context;
    private readonly ICertificadoDigitalService _certificadoService;
    private readonly ApiNfeOptions _options;
    private readonly ILogger<ApiNfeSyncService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ApiNfeSyncService(
        HttpClient httpClient,
        IApplicationDbContext context,
        ICertificadoDigitalService certificadoService,
        IOptions<ApiNfeOptions> options,
        ILogger<ApiNfeSyncService> logger)
    {
        _httpClient = httpClient;
        _context = context;
        _certificadoService = certificadoService;
        _options = options.Value;
        _logger = logger;
    }

    public async Task SincronizarEmpresaAsync(int empresaId, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled) return;

        try
        {
            var empresa = await _context.Empresas
                .AsNoTracking()
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken);

            if (empresa == null) return;

            var cnpjLimpo = OnlyDigits(empresa.Cnpj);
            if (cnpjLimpo.Length != 14) return;

            var regime = await _context.RegimesTributarios
                .AsNoTracking()
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.EmpresaId == empresaId, cancellationToken);

            string crt = ObterCrt(regime?.Regime, empresa.RegimeTributario);
            string ambiente = regime?.Ambiente == AmbienteFiscal.Producao ? "producao" : "homologacao";

            var payload = new
            {
                cnpj = cnpjLimpo,
                razaoSocial = empresa.RazaoSocial,
                nomeFantasia = empresa.NomeFantasia,
                inscricaoEstadual = empresa.InscricaoEstadual,
                inscricaoMunicipal = empresa.InscricaoMunicipal,
                crt,
                uf = string.IsNullOrWhiteSpace(empresa.Uf) ? "SP" : empresa.Uf.Trim().ToUpperInvariant(),
                ibge = empresa.CodigoIbgeMunicipio?.ToString() ?? string.Empty,
                logradouro = string.IsNullOrWhiteSpace(empresa.Logradouro) ? "Nao Informado" : empresa.Logradouro,
                numero = string.IsNullOrWhiteSpace(empresa.Numero) ? "SN" : empresa.Numero,
                complemento = empresa.Complemento,
                bairro = string.IsNullOrWhiteSpace(empresa.Bairro) ? "Centro" : empresa.Bairro,
                cidade = string.IsNullOrWhiteSpace(empresa.Cidade) ? "Nao Informada" : empresa.Cidade,
                cep = OnlyDigits(empresa.Cep),
                telefone = empresa.Telefone,
                ambiente,
                cscId = regime?.IdCscToken,
                cscToken = regime?.CodigoCsc,
                autoContingency = regime?.AutoContingency ?? false,
                reformaAtiva = regime?.ReformaAtiva ?? false
            };

            var res = await _httpClient.PostAsJsonAsync("/v1/empresas", payload, JsonOptions, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                var err = await res.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("Falha ao sincronizar empresa {Cnpj} com api_nfe: {Status} {Erro}", cnpjLimpo, res.StatusCode, err);
                return;
            }

            if (regime != null)
            {
                if (regime.UltimoNumeroNFCe > 0)
                {
                    await _httpClient.PutAsJsonAsync($"/v1/empresas/{cnpjLimpo}/sequencia", new
                    {
                        modelo = "65",
                        serie = regime.SerieNFCePadrao > 0 ? regime.SerieNFCePadrao : 1,
                        ultimoNumero = regime.UltimoNumeroNFCe
                    }, JsonOptions, cancellationToken);
                }

                if (regime.UltimoNumeroNFe > 0)
                {
                    await _httpClient.PutAsJsonAsync($"/v1/empresas/{cnpjLimpo}/sequencia", new
                    {
                        modelo = "55",
                        serie = regime.SerieNFePadrao > 0 ? regime.SerieNFePadrao : 1,
                        ultimoNumero = regime.UltimoNumeroNFe
                    }, JsonOptions, cancellationToken);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao sincronizar empresa {EmpresaId} com api_nfe.", empresaId);
        }
    }

    public Task SincronizarCertificadoAsync(
        int empresaId,
        byte[] pfxBytes,
        string nomeArquivo,
        string senha,
        CancellationToken cancellationToken = default)
        => EnviarCertificadoParaApiNfeAsync(empresaId, pfxBytes, nomeArquivo, senha, cancellationToken);

    public async Task<bool> SincronizarCertificadoDoBancoAsync(
        int empresaId,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled) return false;

        try
        {
            var dados = await _certificadoService.ObterDadosParaSincronizacaoAsync(empresaId, cancellationToken);
            if (dados == null || dados.Value.PfxBytes.Length == 0)
                return false;

            return await EnviarCertificadoParaApiNfeAsync(
                empresaId,
                dados.Value.PfxBytes,
                dados.Value.NomeArquivo,
                dados.Value.Senha,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao obter/descriptografar certificado do banco para sincronizar empresa {EmpresaId}.", empresaId);
            return false;
        }
    }

    private async Task<bool> EnviarCertificadoParaApiNfeAsync(
        int empresaId,
        byte[] pfxBytes,
        string nomeArquivo,
        string senha,
        CancellationToken cancellationToken)
    {
        if (!_options.Enabled || pfxBytes.Length == 0) return false;

        try
        {
            var empresa = await _context.Empresas
                .AsNoTracking()
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken);

            if (empresa == null) return false;

            var cnpjLimpo = OnlyDigits(empresa.Cnpj);
            if (cnpjLimpo.Length != 14) return false;

            await SincronizarEmpresaAsync(empresaId, cancellationToken);

            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(pfxBytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/x-pkcs12");
            form.Add(fileContent, "certificado", string.IsNullOrWhiteSpace(nomeArquivo) ? $"{cnpjLimpo}.pfx" : nomeArquivo);
            form.Add(new StringContent(senha ?? string.Empty), "senha");

            var res = await _httpClient.PostAsync($"/v1/empresas/{cnpjLimpo}/certificado", form, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                var err = await res.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("Falha ao enviar certificado da empresa {Cnpj} para api_nfe: {Status} {Erro}", cnpjLimpo, res.StatusCode, err);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erro ao sincronizar certificado da empresa {EmpresaId} com api_nfe.", empresaId);
            return false;
        }
    }

    private static string ObterCrt(RegimeTributarioEmpresa? regimeEnum, string? regimeTexto)
    {
        if (regimeEnum.HasValue)
        {
            return ((int)regimeEnum.Value).ToString();
        }

        return regimeTexto switch
        {
            "SimplesNacional" => "1",
            "SimplesNacionalExcesso" => "2",
            "RegimeNormal" or "LucroPresumido" or "LucroReal" => "3",
            "MEI" => "4",
            _ => "1"
        };
    }

    private static string OnlyDigits(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : new string(value.Where(char.IsDigit).ToArray());
}
