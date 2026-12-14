using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ERP.Application.Common.Interfaces;
using ERP.Application.Fiscal.Common;
using ERP.Application.Fiscal.DTOs;
using ERP.Domain.Core.Entities.Fiscal;
using ERP.Domain.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.Infrastructure.Services.Fiscal;

/// <summary>
/// Implementação de IFiscalService que delega emissão, eventos e armazenamento XML/PDF
/// para o microsserviço externo api_nfe via HTTP.
/// </summary>
public class ApiNfeFiscalService : IFiscalService
{
    private readonly HttpClient _httpClient;
    private readonly IApplicationDbContext _context;
    private readonly FiscalService _fallbackService;
    private readonly ICepService _cepService;
    private readonly IApiNfeSyncService _apiNfeSync;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ApiNfeFiscalService(
        HttpClient httpClient,
        IApplicationDbContext context,
        FiscalService fallbackService,
        ICepService cepService,
        IApiNfeSyncService apiNfeSync)
    {
        _httpClient = httpClient;
        _context = context;
        _fallbackService = fallbackService;
        _cepService = cepService;
        _apiNfeSync = apiNfeSync;
    }

    public string GerarChaveAcesso(
        string ufEmitente,
        DateTime dataEmissao,
        string cnpjEmitente,
        int modelo,
        int serie,
        int numero,
        int tipoEmissao,
        int codigoNumerico)
        => _fallbackService.GerarChaveAcesso(ufEmitente, dataEmissao, cnpjEmitente, modelo, serie, numero, tipoEmissao, codigoNumerico);

    public Task<string> GerarXmlNotaFiscalAsync(NotaFiscal notaFiscal, CancellationToken cancellationToken = default)
        => _fallbackService.GerarXmlNotaFiscalAsync(notaFiscal, cancellationToken);

    public Task<string> AssinarXmlAsync(int empresaId, string xmlConteudo, string tagId, CancellationToken cancellationToken = default)
        => _fallbackService.AssinarXmlAsync(empresaId, xmlConteudo, tagId, cancellationToken);

    public async Task<EmissaoFiscalResultDto> TransmitirNotaFiscalAsync(
        NotaFiscal notaFiscal,
        CancellationToken cancellationToken = default)
    {
        var empresa = await _context.Empresas
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Id == notaFiscal.EmpresaId, cancellationToken)
            ?? throw new InvalidOperationException("Empresa emitente não encontrada.");

        if (!empresa.CodigoIbgeMunicipio.HasValue || empresa.CodigoIbgeMunicipio.Value <= 0)
        {
            var ibgeResolvido = await _cepService.BuscarCodigoIbgeAsync(empresa.Cep, empresa.Cidade, empresa.Uf, cancellationToken);
            if (ibgeResolvido.HasValue && ibgeResolvido.Value > 0)
            {
                empresa.CodigoIbgeMunicipio = ibgeResolvido.Value;
                await _context.SaveChangesAsync(cancellationToken);
                await _apiNfeSync.SincronizarEmpresaAsync(empresa.Id, cancellationToken);
            }
        }

        if (!notaFiscal.Itens.Any())
        {
            var itensCarregados = await _context.NotaFiscalItens
                .Where(i => i.NotaFiscalId == notaFiscal.Id)
                .OrderBy(i => i.NumeroItem)
                .ToListAsync(cancellationToken);
            foreach (var it in itensCarregados)
            {
                notaFiscal.Itens.Add(it);
            }
        }

        string cnpjLimpo = OnlyDigits(empresa.Cnpj);
        if (cnpjLimpo.Length != 14)
        {
            return new EmissaoFiscalResultDto
            {
                Sucesso = false,
                Mensagem = "CNPJ da empresa emitente inválido para emissão via api_nfe.",
                NotaFiscalId = notaFiscal.Id
            };
        }

        bool isNfce = notaFiscal.Modelo == ModeloDocumentoFiscal.NFCe;
        string endpoint = isNfce ? "/v1/nfce/emitir" : "/v1/nfe/emitir";

        // O ERP é a fonte dos dados: antes de cada emissão, envia os dados atuais da empresa
        // (CSC, IBGE, ambiente, endereço) e alinha a numeração da api_nfe com o número desta nota.
        await _apiNfeSync.SincronizarEmpresaAsync(empresa.Id, cancellationToken);
        await AlinharSequenciaApiNfeAsync(cnpjLimpo, isNfce, notaFiscal.Serie > 0 ? notaFiscal.Serie : 1, notaFiscal.Numero, cancellationToken);

        var itensPayload = notaFiscal.Itens.Select(it => new
        {
            codigo = it.CodigoProduto,
            descricao = it.DescricaoProduto,
            ncm = it.Ncm,
            cfop = it.Cfop,
            unidade = it.UnidadeMedida,
            quantidade = it.Quantidade,
            precoUnitario = it.ValorUnitario,
            valorDesconto = it.ValorDesconto,
            valorFrete = it.ValorFrete,
            valorSeguro = it.ValorSeguro,
            valorOutros = it.ValorOutrasDespesas,
            origem = it.OrigemMercadoria,
            csosn = it.Csosn,
            icmsCst = it.CstIcms,
            icmsAliquota = it.AliquotaIcms,
            pisCst = it.CstPis,
            pisAliquota = it.AliquotaPis,
            cofinsCst = it.CstCofins,
            cofinsAliquota = it.AliquotaCofins,
            ipiAliquota = it.AliquotaIpi,
            ibsAliquota = it.AliquotaIbs,
            cbsAliquota = it.AliquotaCbs
        }).ToList();

        object? destinatarioPayload = BuildDestinatarioPayload(notaFiscal, isNfce);
        var (pagamentosPayload, trocoPayload) = await BuildPagamentosPayloadAsync(notaFiscal, cancellationToken);

        int serieAtual = notaFiscal.Serie > 0 ? notaFiscal.Serie : 1;

        object CriarPayload(string idempotencyKey) => new
        {
            empresaCnpj = cnpjLimpo,
            idempotencyKey,
            serie = serieAtual,
            naturezaOperacao = notaFiscal.NaturezaOperacao,
            tipoOperacao = (int)notaFiscal.TipoOperacao,
            valorFrete = notaFiscal.ValorFrete,
            valorSeguro = notaFiscal.ValorSeguro,
            valorDesconto = notaFiscal.ValorDesconto,
            valorOutros = notaFiscal.ValorOutrasDespesas,
            troco = trocoPayload,
            informacoesAdicionais = notaFiscal.InformacoesComplementares,
            itens = itensPayload,
            pagamentos = pagamentosPayload,
            destinatario = destinatarioPayload
        };

        var body = CriarPayload($"erp-nf-{notaFiscal.Id}");

        HttpResponseMessage response;
        string rawJson;
        try
        {
            response = await _httpClient.PostAsJsonAsync(endpoint, body, JsonOptions, cancellationToken);
            rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            string errMsg = $"Falha de comunicação com api_nfe: {ex.Message}";
            notaFiscal.Status = StatusNotaFiscal.Rejeitada;
            notaFiscal.MotivoStatusSefaz = errMsg;
            await _context.SaveChangesAsync(cancellationToken);

            return new EmissaoFiscalResultDto
            {
                Sucesso = false,
                Mensagem = errMsg,
                NotaFiscalId = notaFiscal.Id,
                MotivoStatus = errMsg
            };
        }

        if (!response.IsSuccessStatusCode)
        {
            string errMsg = TryExtractError(rawJson) ?? $"Erro HTTP {(int)response.StatusCode} na api_nfe";
            if (IndicaFaltaEmpresaOuCertificado(response.StatusCode, errMsg)
                && await _apiNfeSync.SincronizarCertificadoDoBancoAsync(notaFiscal.EmpresaId, cancellationToken))
            {
                try
                {
                    response = await _httpClient.PostAsJsonAsync(endpoint, body, JsonOptions, cancellationToken);
                    rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
                    if (!response.IsSuccessStatusCode)
                    {
                        errMsg = TryExtractError(rawJson) ?? $"Erro HTTP {(int)response.StatusCode} na api_nfe";
                    }
                }
                catch (Exception ex)
                {
                    errMsg = $"Falha de comunicação com api_nfe: {ex.Message}";
                }
            }

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
                {
                    var (codigoErro, camposFaltantes) = TryExtractValidationDetails(rawJson);
                    if (!string.IsNullOrWhiteSpace(codigoErro))
                    {
                        return new EmissaoFiscalResultDto
                        {
                            Sucesso = false,
                            Mensagem = errMsg,
                            MotivoStatus = errMsg,
                            NotaFiscalId = notaFiscal.Id,
                            CodigoErro = codigoErro,
                            ClienteId = notaFiscal.ClienteId,
                            CamposFaltantes = camposFaltantes
                        };
                    }
                }

                notaFiscal.Status = StatusNotaFiscal.Rejeitada;
                notaFiscal.MotivoStatusSefaz = errMsg;
                await _context.SaveChangesAsync(cancellationToken);

                return new EmissaoFiscalResultDto
                {
                    Sucesso = false,
                    Mensagem = errMsg,
                    NotaFiscalId = notaFiscal.Id,
                    MotivoStatus = errMsg
                };
            }
        }

        var apiResp = JsonSerializer.Deserialize<ApiNfeEmitirResponse>(rawJson, JsonOptions);
        var doc = apiResp?.Documento ?? throw new InvalidOperationException("Resposta inválida da api_nfe.");

        const int maxTentativasDuplicidade = 100;
        for (int tentativa = 0; tentativa < maxTentativasDuplicidade && EhRejeicaoDuplicidade(doc); tentativa++)
        {
            int proximoNumero = (doc.Numero > 0 ? doc.Numero : notaFiscal.Numero) + 1;
            await AlinharSequenciaApiNfeAsync(cnpjLimpo, isNfce, serieAtual, proximoNumero, cancellationToken);

            var retryBody = CriarPayload($"erp-nf-{notaFiscal.Id}-n{proximoNumero}");
            try
            {
                var retryResponse = await _httpClient.PostAsJsonAsync(endpoint, retryBody, JsonOptions, cancellationToken);
                var retryJson = await retryResponse.Content.ReadAsStringAsync(cancellationToken);
                if (!retryResponse.IsSuccessStatusCode)
                    break;

                var retryResp = JsonSerializer.Deserialize<ApiNfeEmitirResponse>(retryJson, JsonOptions);
                if (retryResp?.Documento == null)
                    break;

                doc = retryResp.Documento;
            }
            catch
            {
                break;
            }
        }

        notaFiscal.ChaveAcesso = doc.ChaveAcesso ?? notaFiscal.ChaveAcesso;
        int serieRetornada = doc.Serie > 0 ? doc.Serie : notaFiscal.Serie;
        int numeroRetornado = doc.Numero > 0 ? doc.Numero : notaFiscal.Numero;
        if (numeroRetornado != notaFiscal.Numero || serieRetornada != notaFiscal.Serie)
        {
            bool numeroOcupado = await _context.NotasFiscais
                .IgnoreQueryFilters()
                .AnyAsync(n => n.Id != notaFiscal.Id
                    && n.EmpresaId == notaFiscal.EmpresaId
                    && n.Modelo == notaFiscal.Modelo
                    && n.Serie == serieRetornada
                    && n.Numero == numeroRetornado, cancellationToken);
            if (!numeroOcupado)
            {
                notaFiscal.Numero = numeroRetornado;
                notaFiscal.Serie = serieRetornada;
            }
        }
        notaFiscal.ProtocoloAutorizacao = doc.Protocolo;

        if (doc.Numero > 0)
        {
            var regime = await _context.RegimesTributarios
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.EmpresaId == notaFiscal.EmpresaId, cancellationToken);
            if (regime != null)
            {
                if (isNfce && doc.Numero > regime.UltimoNumeroNFCe)
                    regime.UltimoNumeroNFCe = doc.Numero;
                else if (!isNfce && doc.Numero > regime.UltimoNumeroNFe)
                    regime.UltimoNumeroNFe = doc.Numero;
            }
        }
        notaFiscal.MotivoStatusSefaz = doc.Motivo;
        if (int.TryParse(doc.CStat, out int cStatNum))
        {
            notaFiscal.CodigoStatusSefaz = cStatNum;
        }

        bool autorizado = string.Equals(doc.Status, "AUTORIZADO", StringComparison.OrdinalIgnoreCase);
        bool contingencia = string.Equals(doc.Status, "CONTINGENCIA", StringComparison.OrdinalIgnoreCase);

        if (autorizado)
        {
            notaFiscal.Status = StatusNotaFiscal.Autorizada;
            notaFiscal.DataAutorizacao = DateTime.UtcNow;
        }
        else if (contingencia)
        {
            notaFiscal.Status = StatusNotaFiscal.Assinada;
            notaFiscal.TipoEmissao = TipoEmissaoFiscal.ContingenciaOfflineNFCe;
        }
        else
        {
            notaFiscal.Status = StatusNotaFiscal.Rejeitada;
        }

        string? xmlConteudo = await FetchXmlSafeAsync(doc.ChaveAcesso, cancellationToken);
        if (!string.IsNullOrWhiteSpace(xmlConteudo))
        {
            _context.XmlNotasFiscais.Add(new XmlNotaFiscal
            {
                EmpresaId = notaFiscal.EmpresaId,
                NotaFiscalId = notaFiscal.Id,
                TipoXml = autorizado ? TipoXmlNotaFiscal.DistribuicaoProc : TipoXmlNotaFiscal.Envio,
                XmlConteudo = xmlConteudo,
                ChaveAcesso = notaFiscal.ChaveAcesso,
                DataGeracao = DateTime.UtcNow
            });

            if (autorizado || contingencia)
            {
                await ArquivarXmlEmDiscoAsync(notaFiscal, xmlConteudo, cancellationToken);
            }
        }

        await _context.SaveChangesAsync(cancellationToken);

        return new EmissaoFiscalResultDto
        {
            Sucesso = autorizado || contingencia,
            Mensagem = doc.Motivo ?? (autorizado ? "Nota Fiscal autorizada via api_nfe." : "Documento rejeitado."),
            NotaFiscalId = notaFiscal.Id,
            ChaveAcesso = notaFiscal.ChaveAcesso,
            Protocolo = doc.Protocolo,
            CodigoStatus = notaFiscal.CodigoStatusSefaz ?? 0,
            MotivoStatus = doc.Motivo ?? string.Empty,
            XmlEnvio = xmlConteudo,
            XmlRetorno = xmlConteudo
        };
    }

    public async Task<CancelamentoFiscalResultDto> CancelarNotaFiscalAsync(
        NotaFiscal notaFiscal,
        string justificativa,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notaFiscal.ChaveAcesso))
        {
            return new CancelamentoFiscalResultDto { Sucesso = false, Mensagem = "Chave de acesso não encontrada." };
        }

        var response = await _httpClient.PostAsJsonAsync(
            $"/v1/documentos/{notaFiscal.ChaveAcesso}/cancelar",
            new { justificativa },
            JsonOptions,
            cancellationToken);

        string raw = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return new CancelamentoFiscalResultDto
            {
                Sucesso = false,
                Mensagem = TryExtractError(raw) ?? $"Erro HTTP {(int)response.StatusCode} ao cancelar."
            };
        }

        var evtResp = JsonSerializer.Deserialize<ApiNfeEventoResponse>(raw, JsonOptions);
        var sefaz = evtResp?.RespostaSefaz;
        bool ok = string.Equals(sefaz?.Status, "AUTORIZADO", StringComparison.OrdinalIgnoreCase);

        if (ok)
        {
            notaFiscal.Status = StatusNotaFiscal.Cancelada;
            notaFiscal.DataCancelamento = DateTime.UtcNow;
            notaFiscal.MotivoCancelamento = justificativa.Trim();
            notaFiscal.ProtocoloCancelamento = sefaz?.Protocolo;
            await _context.SaveChangesAsync(cancellationToken);
        }

        int.TryParse(sefaz?.CStat, out int cStat);
        return new CancelamentoFiscalResultDto
        {
            Sucesso = ok,
            Mensagem = sefaz?.Motivo ?? (ok ? "Cancelamento autorizado." : "Cancelamento rejeitado."),
            Protocolo = sefaz?.Protocolo,
            CodigoStatus = cStat,
            MotivoStatus = sefaz?.Motivo ?? string.Empty
        };
    }

    public async Task<CartaCorrecaoResultDto> TransmitirCartaCorrecaoAsync(
        NotaFiscal notaFiscal,
        CartaCorrecao cartaCorrecao,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notaFiscal.ChaveAcesso))
        {
            return new CartaCorrecaoResultDto { Sucesso = false, Mensagem = "Chave de acesso não encontrada." };
        }

        var response = await _httpClient.PostAsJsonAsync(
            $"/v1/documentos/{notaFiscal.ChaveAcesso}/cce",
            new { correcao = cartaCorrecao.CorrecaoTexto },
            JsonOptions,
            cancellationToken);

        string raw = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return new CartaCorrecaoResultDto
            {
                Sucesso = false,
                Mensagem = TryExtractError(raw) ?? $"Erro HTTP {(int)response.StatusCode} ao enviar CC-e."
            };
        }

        var evtResp = JsonSerializer.Deserialize<ApiNfeEventoResponse>(raw, JsonOptions);
        var sefaz = evtResp?.RespostaSefaz;
        bool ok = string.Equals(sefaz?.Status, "AUTORIZADO", StringComparison.OrdinalIgnoreCase);
        int.TryParse(sefaz?.CStat, out int cStat);

        cartaCorrecao.SequenciaEvento = evtResp?.Evento?.Sequencia ?? 1;
        cartaCorrecao.ProtocoloHomologacao = sefaz?.Protocolo;
        cartaCorrecao.CodigoStatusSefaz = cStat;
        cartaCorrecao.MotivoStatusSefaz = sefaz?.Motivo;
        await _context.SaveChangesAsync(cancellationToken);

        return new CartaCorrecaoResultDto
        {
            Sucesso = ok,
            Mensagem = sefaz?.Motivo ?? (ok ? "Carta de Correção registrada." : "Carta de Correção rejeitada."),
            SequenciaEvento = cartaCorrecao.SequenciaEvento,
            Protocolo = sefaz?.Protocolo,
            CodigoStatus = cStat,
            MotivoStatus = sefaz?.Motivo ?? string.Empty
        };
    }

    public async Task<ConsultaStatusSefazResultDto> ConsultarStatusSefazAsync(
        int empresaId,
        CancellationToken cancellationToken = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var regime = await _context.RegimesTributarios
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.EmpresaId == empresaId, cancellationToken);
        var empresa = await _context.Empresas
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken);

        var ambiente = regime?.Ambiente ?? AmbienteFiscal.Homologacao;

        try
        {
            var res = await _httpClient.GetAsync("/health", cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                sw.Stop();
                return new ConsultaStatusSefazResultDto
                {
                    Online = false,
                    CodigoStatus = (int)res.StatusCode,
                    Motivo = $"api_nfe Indisponível (HTTP {(int)res.StatusCode})",
                    Ambiente = ambiente,
                    TempoRespostaMs = sw.ElapsedMilliseconds,
                    DataConsulta = DateTime.UtcNow
                };
            }

            string cnpjLimpo = OnlyDigits(empresa?.Cnpj);
            if (cnpjLimpo.Length == 14)
            {
                var certRes = await _httpClient.GetAsync($"/v1/empresas/{cnpjLimpo}/certificado", cancellationToken);
                var (precisaSync, statusResult) = await AvaliarRespostaCertificadoAsync(certRes, ambiente, sw, cancellationToken);

                if (precisaSync && await _apiNfeSync.SincronizarCertificadoDoBancoAsync(empresaId, cancellationToken))
                {
                    certRes = await _httpClient.GetAsync($"/v1/empresas/{cnpjLimpo}/certificado", cancellationToken);
                    (_, statusResult) = await AvaliarRespostaCertificadoAsync(certRes, ambiente, sw, cancellationToken);
                }

                if (statusResult != null)
                {
                    sw.Stop();
                    statusResult.TempoRespostaMs = sw.ElapsedMilliseconds;
                    return statusResult;
                }

                sw.Stop();
            }
            else
            {
                sw.Stop();
            }

            return new ConsultaStatusSefazResultDto
            {
                Online = true,
                CodigoStatus = 107,
                Motivo = "api_nfe Online, Empresa e Certificado A1 prontos",
                Ambiente = ambiente,
                TempoRespostaMs = sw.ElapsedMilliseconds,
                DataConsulta = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ConsultaStatusSefazResultDto
            {
                Online = false,
                CodigoStatus = 503,
                Motivo = $"Falha ao conectar na api_nfe: {ex.Message}",
                Ambiente = ambiente,
                TempoRespostaMs = sw.ElapsedMilliseconds,
                DataConsulta = DateTime.UtcNow
            };
        }
    }

    public async Task<byte[]?> BaixarDanfePdfAsync(
        string chaveAcesso,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(chaveAcesso)) return null;
        try
        {
            var res = await _httpClient.GetAsync($"/v1/documentos/{chaveAcesso}/pdf", cancellationToken);
            if (!res.IsSuccessStatusCode) return null;
            return await res.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch
        {
            return null;
        }
    }

    public async Task<InutilizacaoFiscalResultDto> InutilizarNumeracaoAsync(
        int empresaId,
        ModeloDocumentoFiscal modelo,
        int serie,
        int numeroInicial,
        int numeroFinal,
        string justificativa,
        CancellationToken cancellationToken = default)
    {
        if (numeroInicial <= 0 || numeroFinal < numeroInicial)
        {
            return new InutilizacaoFiscalResultDto { Sucesso = false, Mensagem = "Faixa de numeração inválida." };
        }

        if (string.IsNullOrWhiteSpace(justificativa) || justificativa.Trim().Length < 15)
        {
            return new InutilizacaoFiscalResultDto { Sucesso = false, Mensagem = "Justificativa deve ter no mínimo 15 caracteres." };
        }

        var empresa = await _context.Empresas
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken);

        string cnpjLimpo = OnlyDigits(empresa?.Cnpj);
        if (cnpjLimpo.Length != 14)
        {
            return new InutilizacaoFiscalResultDto { Sucesso = false, Mensagem = "CNPJ da empresa inválido." };
        }

        var payload = new
        {
            empresaCnpj = cnpjLimpo,
            modelo = modelo == ModeloDocumentoFiscal.NFCe ? "65" : "55",
            serie,
            numeroInicial,
            numeroFinal,
            justificativa = justificativa.Trim()
        };

        try
        {
            var res = await _httpClient.PostAsJsonAsync("/v1/inutilizar", payload, JsonOptions, cancellationToken);
            var raw = await res.Content.ReadAsStringAsync(cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return new InutilizacaoFiscalResultDto
                {
                    Sucesso = false,
                    Mensagem = TryExtractError(raw) ?? $"Erro HTTP {(int)res.StatusCode} ao inutilizar numeração."
                };
            }

            var sefaz = JsonSerializer.Deserialize<ApiNfeSefazResult>(raw, JsonOptions);
            bool ok = string.Equals(sefaz?.Status, "AUTORIZADO", StringComparison.OrdinalIgnoreCase);
            int.TryParse(sefaz?.CStat, out int cStat);

            int atualizadas = 0;
            if (ok)
            {
                var notasLocais = await _context.NotasFiscais
                    .IgnoreQueryFilters()
                    .Where(n => n.EmpresaId == empresaId
                                && n.Modelo == modelo
                                && n.Serie == serie
                                && n.Numero >= numeroInicial
                                && n.Numero <= numeroFinal
                                && (n.Status == StatusNotaFiscal.Rascunho || n.Status == StatusNotaFiscal.Rejeitada))
                    .ToListAsync(cancellationToken);

                foreach (var nf in notasLocais)
                {
                    nf.Status = StatusNotaFiscal.Inutilizada;
                    nf.CodigoStatusSefaz = cStat > 0 ? cStat : 102;
                    nf.MotivoStatusSefaz = sefaz?.Motivo ?? $"Inutilizado: {justificativa.Trim()}";
                }
                atualizadas = notasLocais.Count;
                await _context.SaveChangesAsync(cancellationToken);
            }

            return new InutilizacaoFiscalResultDto
            {
                Sucesso = ok,
                Mensagem = sefaz?.Motivo ?? (ok ? "Numeração inutilizada com sucesso." : "Inutilização rejeitada."),
                Protocolo = sefaz?.Protocolo,
                CodigoStatus = cStat,
                MotivoStatus = sefaz?.Motivo ?? string.Empty,
                NotasLocaisAtualizadas = atualizadas
            };
        }
        catch (Exception ex)
        {
            return new InutilizacaoFiscalResultDto
            {
                Sucesso = false,
                Mensagem = $"Falha de comunicação com api_nfe: {ex.Message}"
            };
        }
    }

    public async Task<RetentativaContingenciaResultDto> RetentarContingenciaAsync(
        NotaFiscal notaFiscal,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notaFiscal.ChaveAcesso))
        {
            return new RetentativaContingenciaResultDto
            {
                Sucesso = false,
                NotaFiscalId = notaFiscal.Id,
                Mensagem = "Chave de acesso não encontrada."
            };
        }

        try
        {
            var res = await _httpClient.PostAsync($"/v1/documentos/{notaFiscal.ChaveAcesso}/retentar", null, cancellationToken);
            var raw = await res.Content.ReadAsStringAsync(cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                return new RetentativaContingenciaResultDto
                {
                    Sucesso = false,
                    NotaFiscalId = notaFiscal.Id,
                    Mensagem = TryExtractError(raw) ?? $"Erro HTTP {(int)res.StatusCode} ao retentar contingência."
                };
            }

            var doc = JsonSerializer.Deserialize<ApiNfeDocumentoDto>(raw, JsonOptions);
            bool autorizado = string.Equals(doc?.Status, "AUTORIZADO", StringComparison.OrdinalIgnoreCase);
            bool aindaContingencia = string.Equals(doc?.Status, "CONTINGENCIA", StringComparison.OrdinalIgnoreCase);
            int.TryParse(doc?.CStat, out int cStat);

            if (!string.IsNullOrWhiteSpace(doc?.Protocolo))
                notaFiscal.ProtocoloAutorizacao = doc.Protocolo;
            if (cStat > 0)
                notaFiscal.CodigoStatusSefaz = cStat;
            if (!string.IsNullOrWhiteSpace(doc?.Motivo))
                notaFiscal.MotivoStatusSefaz = doc.Motivo;

            if (autorizado)
            {
                notaFiscal.Status = StatusNotaFiscal.Autorizada;
                notaFiscal.DataAutorizacao = DateTime.UtcNow;

                string? xmlConteudo = await FetchXmlSafeAsync(notaFiscal.ChaveAcesso, cancellationToken);
                if (!string.IsNullOrWhiteSpace(xmlConteudo))
                {
                    _context.XmlNotasFiscais.Add(new XmlNotaFiscal
                    {
                        EmpresaId = notaFiscal.EmpresaId,
                        NotaFiscalId = notaFiscal.Id,
                        TipoXml = TipoXmlNotaFiscal.DistribuicaoProc,
                        XmlConteudo = xmlConteudo,
                        ChaveAcesso = notaFiscal.ChaveAcesso,
                        DataGeracao = DateTime.UtcNow
                    });
                }
            }
            else if (!aindaContingencia)
            {
                notaFiscal.Status = StatusNotaFiscal.Rejeitada;
            }

            await _context.SaveChangesAsync(cancellationToken);

            return new RetentativaContingenciaResultDto
            {
                Sucesso = autorizado,
                Autorizada = autorizado,
                NotaFiscalId = notaFiscal.Id,
                Protocolo = notaFiscal.ProtocoloAutorizacao,
                CodigoStatus = cStat,
                MotivoStatus = doc?.Motivo ?? string.Empty,
                Mensagem = autorizado
                    ? "Nota em contingência autorizada com sucesso!"
                    : (aindaContingencia ? "SEFAZ ainda indisponível; nota permanece em contingência." : (doc?.Motivo ?? "Nota rejeitada na retentativa."))
            };
        }
        catch (Exception ex)
        {
            return new RetentativaContingenciaResultDto
            {
                Sucesso = false,
                NotaFiscalId = notaFiscal.Id,
                Mensagem = $"Falha de comunicação com api_nfe: {ex.Message}"
            };
        }
    }

    private async Task<(object[] pagamentos, decimal troco)> BuildPagamentosPayloadAsync(NotaFiscal nf, CancellationToken ct)
    {
        if (nf.VendaPdvId.HasValue)
        {
            var vendaPdv = await _context.VendasPdv
                .AsNoTracking()
                .Include(v => v.Pagamentos)
                    .ThenInclude(p => p.FormaPagamento)
                .FirstOrDefaultAsync(v => v.Id == nf.VendaPdvId.Value, ct);

            if (vendaPdv != null && vendaPdv.Pagamentos.Count > 0)
            {
                var lista = vendaPdv.Pagamentos
                    .Where(p => p.Valor > 0)
                    .Select(p => (object)new
                    {
                        tipo = MapearTipoPagamentoSefaz(p.FormaPagamento?.Tipo, p.DescricaoForma),
                        valor = p.Valor
                    })
                    .ToArray();

                if (lista.Length > 0)
                {
                    return (lista, vendaPdv.Troco);
                }
            }
        }

        if (nf.PedidoVendaId.HasValue)
        {
            var pedido = await _context.PedidosVenda
                .AsNoTracking()
                .Include(p => p.FormaPagamento)
                .FirstOrDefaultAsync(p => p.Id == nf.PedidoVendaId.Value, ct);

            if (pedido?.FormaPagamento != null)
            {
                string tipo = MapearTipoPagamentoSefaz(pedido.FormaPagamento.Tipo, pedido.FormaPagamento.Nome);
                return (new object[] { new { tipo, valor = nf.ValorTotalNota } }, 0m);
            }
        }

        return (new object[] { new { tipo = "01", valor = nf.ValorTotalNota } }, 0m);
    }

    private static string MapearTipoPagamentoSefaz(TipoFormaPagamento? tipo, string? descricao)
    {
        if (tipo.HasValue)
        {
            return tipo.Value switch
            {
                TipoFormaPagamento.Dinheiro => "01",
                TipoFormaPagamento.Cheque => "02",
                TipoFormaPagamento.CartaoCredito => "03",
                TipoFormaPagamento.CartaoDebito => "04",
                TipoFormaPagamento.Boleto => "15",
                TipoFormaPagamento.Pix => "17",
                TipoFormaPagamento.Transferencia => "18",
                _ => "99"
            };
        }

        var desc = (descricao ?? string.Empty).Trim().ToUpperInvariant();
        if (desc.Contains("PIX")) return "17";
        if (desc.Contains("CRÉDITO") || desc.Contains("CREDITO")) return "03";
        if (desc.Contains("DÉBITO") || desc.Contains("DEBITO")) return "04";
        if (desc.Contains("CHEQUE")) return "02";
        if (desc.Contains("BOLETO")) return "15";
        if (desc.Contains("TRANSF")) return "18";
        if (desc.Contains("DINHEIRO")) return "01";
        return "99";
    }

    private async Task ArquivarXmlEmDiscoAsync(NotaFiscal notaFiscal, string xmlConteudo, CancellationToken ct)
    {
        try
        {
            var pastaConfigurada = await _context.RegimesTributarios
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.EmpresaId == notaFiscal.EmpresaId)
                .Select(r => r.PastaArquivamentoXml)
                .FirstOrDefaultAsync(ct);

            var pastaBase = !string.IsNullOrWhiteSpace(pastaConfigurada)
                ? pastaConfigurada.Trim()
                : (Directory.Exists("/app/xmls") ? "/app/xmls" : null);
            if (string.IsNullOrWhiteSpace(pastaBase)) return;

            var dataRef = notaFiscal.DataAutorizacao ?? notaFiscal.DataEmissao;
            var subpastaMes = Path.Combine(pastaBase, dataRef.ToString("yyyy-MM"));
            Directory.CreateDirectory(subpastaMes);

            var nomeArquivo = $"{(string.IsNullOrWhiteSpace(notaFiscal.ChaveAcesso) ? $"NF_{notaFiscal.Numero}" : notaFiscal.ChaveAcesso)}.xml";
            await File.WriteAllTextAsync(Path.Combine(subpastaMes, nomeArquivo), xmlConteudo, System.Text.Encoding.UTF8, ct);
        }
        catch
        {
            // Não interrompe a autorização fiscal caso haja falha de permissão ou caminho inválido em disco
        }
    }

    private async Task<string?> FetchXmlSafeAsync(string? chaveAcesso, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(chaveAcesso)) return null;
        try
        {
            var res = await _httpClient.GetAsync($"/v1/documentos/{chaveAcesso}/xml", ct);
            return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync(ct) : null;
        }
        catch
        {
            return null;
        }
    }

    private static object? BuildDestinatarioPayload(NotaFiscal nf, bool isNfce)
    {
        string doc = OnlyDigits(nf.DestinatarioCpfCnpj);
        bool isPlaceholder = doc == "00000000000" || doc == "00000000000000";
        if (isNfce && (doc.Length != 11 && doc.Length != 14 || isPlaceholder))
        {
            return null;
        }

        return new
        {
            cpf = doc.Length == 11 ? doc : null,
            cnpj = doc.Length == 14 ? doc : null,
            nome = nf.DestinatarioRazaoSocial,
            inscricaoEstadual = OnlyDigits(nf.DestinatarioInscricaoEstadual),
            endereco = new
            {
                logradouro = isNfce
                    ? (nf.DestinatarioLogradouro ?? "Nao Informado")
                    : (string.IsNullOrWhiteSpace(nf.DestinatarioLogradouro) ? null : nf.DestinatarioLogradouro.Trim()),
                numero = isNfce
                    ? (nf.DestinatarioNumero ?? "SN")
                    : (string.IsNullOrWhiteSpace(nf.DestinatarioNumero) ? null : nf.DestinatarioNumero.Trim()),
                bairro = isNfce
                    ? (nf.DestinatarioBairro ?? "Centro")
                    : (string.IsNullOrWhiteSpace(nf.DestinatarioBairro) ? null : nf.DestinatarioBairro.Trim()),
                ibge = OnlyDigits(nf.DestinatarioCodigoIbgeMunicipio),
                cidade = nf.DestinatarioMunicipio ?? "",
                uf = nf.DestinatarioUf,
                cep = OnlyDigits(nf.DestinatarioCep)
            }
        };
    }

    private static string OnlyDigits(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : new string(value.Where(char.IsDigit).ToArray());

    private static string? TryExtractError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var err)) return err.GetString();
        }
        catch { }
        return null;
    }

    private static (string? Codigo, List<CampoFaltanteFiscalDto> Campos) TryExtractValidationDetails(string json)
    {
        var campos = new List<CampoFaltanteFiscalDto>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? codigo = root.TryGetProperty("codigo", out var codProp) ? codProp.GetString() : null;
            if (root.TryGetProperty("camposFaltantes", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var campo = item.TryGetProperty("campo", out var c) ? c.GetString() ?? "" : "";
                    var label = item.TryGetProperty("label", out var l) ? l.GetString() ?? campo : campo;
                    if (!string.IsNullOrWhiteSpace(label))
                    {
                        campos.Add(new CampoFaltanteFiscalDto(campo, label));
                    }
                }
            }
            return (codigo, campos);
        }
        catch
        {
            return (null, campos);
        }
    }

    private static bool EhRejeicaoDuplicidade(ApiNfeDocumentoDto doc)
    {
        if (string.Equals(doc.Status, "AUTORIZADO", StringComparison.OrdinalIgnoreCase)
            || string.Equals(doc.Status, "CONTINGENCIA", StringComparison.OrdinalIgnoreCase))
            return false;

        if (doc.CStat == "204" || doc.CStat == "206" || doc.CStat == "539")
            return true;

        return !string.IsNullOrWhiteSpace(doc.Motivo)
            && (doc.Motivo.Contains("duplicidade", StringComparison.OrdinalIgnoreCase)
                || doc.Motivo.Contains("inutilizada", StringComparison.OrdinalIgnoreCase));
    }

    private async Task AlinharSequenciaApiNfeAsync(
        string cnpjLimpo,
        bool isNfce,
        int serie,
        int numeroNota,
        CancellationToken cancellationToken)
    {
        if (numeroNota <= 0) return;
        try
        {
            await _httpClient.PutAsJsonAsync($"/v1/empresas/{cnpjLimpo}/sequencia", new
            {
                modelo = isNfce ? "65" : "55",
                serie,
                ultimoNumero = numeroNota - 1
            }, JsonOptions, cancellationToken);
        }
        catch
        {
            // Se falhar, a emissão segue e o número retornado pela api_nfe é tratado depois.
        }
    }

    private static bool IndicaFaltaEmpresaOuCertificado(System.Net.HttpStatusCode statusCode, string? errMsg)
    {
        if (statusCode == System.Net.HttpStatusCode.NotFound)
            return true;

        if (string.IsNullOrWhiteSpace(errMsg))
            return false;

        var m = errMsg.ToLowerInvariant();
        return m.Contains("sem certificado")
            || m.Contains("não configurado")
            || m.Contains("nao configurado")
            || m.Contains("certificado não enviado")
            || m.Contains("certificado nao enviado")
            || m.Contains("certificado não encontrado")
            || m.Contains("certificado nao encontrado")
            || m.Contains("empresa não encontrada")
            || m.Contains("empresa nao encontrada")
            || m.Contains("empresa não sincronizada")
            || m.Contains("empresa nao sincronizada");
    }

    private static async Task<(bool PrecisaSync, ConsultaStatusSefazResultDto? Resultado)> AvaliarRespostaCertificadoAsync(
        HttpResponseMessage certRes,
        AmbienteFiscal ambiente,
        System.Diagnostics.Stopwatch sw,
        CancellationToken cancellationToken)
    {
        if (certRes.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return (true, new ConsultaStatusSefazResultDto
            {
                Online = true,
                CodigoStatus = 404,
                Motivo = "api_nfe Online, mas empresa ainda não sincronizada no emissor.",
                Ambiente = ambiente,
                TempoRespostaMs = sw.ElapsedMilliseconds,
                DataConsulta = DateTime.UtcNow
            });
        }

        if (certRes.IsSuccessStatusCode)
        {
            var certJson = await certRes.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(certJson);
            bool exists = doc.RootElement.TryGetProperty("exists", out var exProp) && exProp.GetBoolean();
            bool hasError = doc.RootElement.TryGetProperty("error", out var errProp)
                && errProp.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(errProp.GetString());

            if (!exists && !hasError)
            {
                return (true, new ConsultaStatusSefazResultDto
                {
                    Online = true,
                    CodigoStatus = 400,
                    Motivo = "api_nfe Online, mas sem certificado A1 enviado.",
                    Ambiente = ambiente,
                    TempoRespostaMs = sw.ElapsedMilliseconds,
                    DataConsulta = DateTime.UtcNow
                });
            }

            if (hasError)
            {
                return (false, new ConsultaStatusSefazResultDto
                {
                    Online = true,
                    CodigoStatus = 400,
                    Motivo = $"api_nfe Online, certificado inválido: {errProp.GetString()}",
                    Ambiente = ambiente,
                    TempoRespostaMs = sw.ElapsedMilliseconds,
                    DataConsulta = DateTime.UtcNow
                });
            }
        }

        return (false, null);
    }

    private sealed class ApiNfeEmitirResponse
    {
        public bool Idempotent { get; set; }
        public ApiNfeDocumentoDto? Documento { get; set; }
    }

    private sealed class ApiNfeDocumentoDto
    {
        public string? ChaveAcesso { get; set; }
        public int Numero { get; set; }
        public int Serie { get; set; }
        public string? Status { get; set; }
        public string? Protocolo { get; set; }
        public string? Motivo { get; set; }
        public string? CStat { get; set; }
    }

    private sealed class ApiNfeEventoResponse
    {
        public ApiNfeSefazResult? RespostaSefaz { get; set; }
        public ApiNfeEventoDto? Evento { get; set; }
    }

    private sealed class ApiNfeSefazResult
    {
        public string? Status { get; set; }
        public string? CStat { get; set; }
        public string? Protocolo { get; set; }
        public string? Motivo { get; set; }
    }

    private sealed class ApiNfeEventoDto
    {
        public int Sequencia { get; set; }
    }
}
