using ERP.Application.Common.Interfaces;
using ERP.Application.Fiscal.Common;
using ERP.Application.Fiscal.DTOs;
using ERP.Domain.Core.Entities.Fiscal;
using ERP.Domain.Core.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Application.Fiscal.Commands;

public class EmitirNotaFiscalCommand : IRequest<EmissaoFiscalResultDto>
{
    public int? PedidoVendaId { get; set; }
    public int? EntradaMercadoriaId { get; set; }
    public int? VendaPdvId { get; set; }
    public ModeloDocumentoFiscal Modelo { get; set; } = ModeloDocumentoFiscal.NFe;
    public TipoOperacaoFiscal TipoOperacao { get; set; } = TipoOperacaoFiscal.Saida;
    public string NaturezaOperacao { get; set; } = "VENDA DE MERCADORIAS";

    // Destinatário
    public int? ClienteId { get; set; }
    public int? FornecedorId { get; set; }
    public string? DestinatarioCpfCnpj { get; set; }
    public string? DestinatarioRazaoSocial { get; set; }
    public string? DestinatarioInscricaoEstadual { get; set; }
    public string? DestinatarioEmail { get; set; }
    public string? DestinatarioTelefone { get; set; }

    public string? DestinatarioLogradouro { get; set; }
    public string? DestinatarioNumero { get; set; }
    public string? DestinatarioComplemento { get; set; }
    public string? DestinatarioBairro { get; set; }
    public string? DestinatarioMunicipio { get; set; }
    public string? DestinatarioCodigoIbgeMunicipio { get; set; }
    public string DestinatarioUf { get; set; } = "SP";
    public string? DestinatarioCep { get; set; }

    // Itens da Nota
    public List<CalculoItemInputDto> Itens { get; set; } = new();
    public string? InformacoesComplementares { get; set; }
    public bool TransmitirImediatamente { get; set; } = true;
}

public class EmitirNotaFiscalCommandHandler : IRequestHandler<EmitirNotaFiscalCommand, EmissaoFiscalResultDto>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _currentEmpresaService;
    private readonly ICalculoTributarioService _calculoTributarioService;
    private readonly IFiscalService _fiscalService;

    public EmitirNotaFiscalCommandHandler(
        IApplicationDbContext context,
        ICurrentEmpresaService currentEmpresaService,
        ICalculoTributarioService calculoTributarioService,
        IFiscalService fiscalService)
    {
        _context = context;
        _currentEmpresaService = currentEmpresaService;
        _calculoTributarioService = calculoTributarioService;
        _fiscalService = fiscalService;
    }

    public async Task<EmissaoFiscalResultDto> Handle(EmitirNotaFiscalCommand request, CancellationToken cancellationToken)
    {
        int empresaId = _currentEmpresaService.EmpresaId
            ?? throw new InvalidOperationException("Empresa ativa não identificada na sessão.");

        var regime = await _context.RegimesTributarios
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.EmpresaId == empresaId, cancellationToken);

        var empresa = await _context.Empresas
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken)
            ?? throw new InvalidOperationException("Dados da empresa emitente não encontrados.");

        var itensCalculo = new List<CalculoItemInputDto>();
        string ufDestino = request.DestinatarioUf;
        int? clienteId = request.ClienteId;
        string cpfCnpj = request.DestinatarioCpfCnpj ?? "";
        string razaoSocial = request.DestinatarioRazaoSocial ?? "";
        string? ie = request.DestinatarioInscricaoEstadual;
        string? email = request.DestinatarioEmail;
        string? telefone = request.DestinatarioTelefone;
        string? logradouro = request.DestinatarioLogradouro;
        string? numero = request.DestinatarioNumero;
        string? complemento = request.DestinatarioComplemento;
        string? bairro = request.DestinatarioBairro;
        string? municipio = request.DestinatarioMunicipio;
        string? cMun = request.DestinatarioCodigoIbgeMunicipio;
        string? cep = request.DestinatarioCep;
        int? faturamentoId = null;
        int? serieTerminalNfce = null;

        // 1. Se originado de Pedido de Venda
        if (request.PedidoVendaId.HasValue && request.PedidoVendaId.Value > 0)
        {
            var pedido = await _context.PedidosVenda.AsNoTracking()
                .Include(p => p.Cliente)
                    .ThenInclude(c => c!.Enderecos)
                .Include(p => p.Itens)
                    .ThenInclude(i => i.Produto)
                .FirstOrDefaultAsync(p => p.Id == request.PedidoVendaId.Value && p.EmpresaId == empresaId, cancellationToken)
                ?? throw new KeyNotFoundException($"Pedido de Venda #{request.PedidoVendaId} não encontrado.");

            clienteId = pedido.ClienteId;
            cpfCnpj = pedido.Cliente?.CpfCnpj ?? cpfCnpj;
            razaoSocial = pedido.Cliente?.Nome ?? razaoSocial;
            ie = pedido.Cliente?.InscricaoEstadual ?? ie;
            email = pedido.Cliente?.Email ?? email;
            telefone = pedido.Cliente?.Telefone ?? telefone;

            var enderecoCliente = pedido.Cliente?.Enderecos.FirstOrDefault(e => e.Principal) 
                               ?? pedido.Cliente?.Enderecos.FirstOrDefault();
            if (enderecoCliente != null)
            {
                logradouro = enderecoCliente.Logradouro;
                numero = enderecoCliente.Numero ?? numero;
                bairro = enderecoCliente.Bairro ?? bairro;
                municipio = enderecoCliente.Cidade;
                ufDestino = !string.IsNullOrWhiteSpace(enderecoCliente.Uf) ? enderecoCliente.Uf : ufDestino;
                cep = enderecoCliente.Cep;
                cMun = enderecoCliente.CodigoIbge?.ToString() ?? cMun;
            }

            // Faturamento associado (se houver)
            var faturamento = await _context.Faturamentos.AsNoTracking()
                .FirstOrDefaultAsync(f => f.PedidoVendaId == pedido.Id && f.EmpresaId == empresaId, cancellationToken);
            faturamentoId = faturamento?.Id;

            var itensProdutoPedido = pedido.Itens.Where(i => i.TipoItem == TipoItemVenda.Produto).ToList();
            decimal baseTotalItens = itensProdutoPedido.Sum(i => Math.Max(0m, i.SubTotal));
            decimal somaDescontoItens = itensProdutoPedido.Sum(i => i.ValorDesconto);
            decimal descontoGeralRestante = Math.Max(0m, pedido.ValorDesconto - somaDescontoItens);
            decimal freteRestante = Math.Max(0m, pedido.ValorFrete);
            decimal descontoRestante = descontoGeralRestante;

            for (int idx = 0; idx < itensProdutoPedido.Count; idx++)
            {
                var itemPedido = itensProdutoPedido[idx];
                bool ehUltimo = idx == itensProdutoPedido.Count - 1;

                decimal freteItem = 0m;
                if (pedido.ValorFrete > 0)
                {
                    if (ehUltimo)
                    {
                        freteItem = Math.Max(0m, Math.Round(freteRestante, 2));
                    }
                    else
                    {
                        var proporcao = baseTotalItens > 0
                            ? Math.Max(0m, itemPedido.SubTotal) / baseTotalItens
                            : 1m / itensProdutoPedido.Count;
                        freteItem = Math.Round(pedido.ValorFrete * proporcao, 2);
                        freteRestante -= freteItem;
                    }
                }

                decimal descontoItem = itemPedido.ValorDesconto;
                if (descontoGeralRestante > 0)
                {
                    if (ehUltimo)
                    {
                        descontoItem += Math.Max(0m, Math.Round(descontoRestante, 2));
                    }
                    else
                    {
                        var proporcao = baseTotalItens > 0
                            ? Math.Max(0m, itemPedido.SubTotal) / baseTotalItens
                            : 1m / itensProdutoPedido.Count;
                        var rateioDesc = Math.Round(descontoGeralRestante * proporcao, 2);
                        descontoItem += rateioDesc;
                        descontoRestante -= rateioDesc;
                    }
                }

                itensCalculo.Add(new CalculoItemInputDto
                {
                    ProdutoId = itemPedido.ProdutoId,
                    Codigo = itemPedido.Produto?.Codigo ?? $"PRD-{itemPedido.ProdutoId ?? 0}",
                    Descricao = !string.IsNullOrWhiteSpace(itemPedido.Produto?.Nome) ? itemPedido.Produto.Nome : (string.IsNullOrWhiteSpace(itemPedido.Descricao) ? "Produto" : itemPedido.Descricao),
                    Ncm = itemPedido.Produto?.Ncm ?? "00000000",
                    Cfop = itemPedido.Produto?.Cfop ?? (ufDestino == empresa.Uf ? "5102" : "6102"),
                    UnidadeMedida = "UN",
                    Quantidade = itemPedido.Quantidade,
                    ValorUnitario = itemPedido.PrecoUnitario,
                    Desconto = descontoItem,
                    Frete = freteItem,
                    Seguro = 0,
                    OutrasDespesas = 0,
                    OrigemMercadoria = 0
                });
            }
        }
        else if (request.VendaPdvId.HasValue && request.VendaPdvId.Value > 0)
        {
            var vendaPdv = await _context.VendasPdv.AsNoTracking()
                .IgnoreQueryFilters()
                .Include(v => v.TerminalPdv)
                .Include(v => v.Cliente)
                    .ThenInclude(c => c!.Enderecos)
                .Include(v => v.Itens)
                    .ThenInclude(i => i.Produto)
                .FirstOrDefaultAsync(v => v.Id == request.VendaPdvId.Value && v.EmpresaId == empresaId, cancellationToken)
                ?? throw new KeyNotFoundException($"Venda PDV #{request.VendaPdvId} não encontrada.");

            serieTerminalNfce = vendaPdv.TerminalPdv?.SerieNFCe;

            clienteId = vendaPdv.ClienteId;
            cpfCnpj = vendaPdv.Cliente?.CpfCnpj ?? vendaPdv.ConsumidorCpf ?? cpfCnpj;
            razaoSocial = vendaPdv.Cliente?.Nome ?? vendaPdv.ConsumidorNome ?? razaoSocial;
            ie = vendaPdv.Cliente?.InscricaoEstadual ?? ie;
            email = vendaPdv.Cliente?.Email ?? email;
            telefone = vendaPdv.Cliente?.Telefone ?? telefone;

            var enderecoCliente = vendaPdv.Cliente?.Enderecos.FirstOrDefault(e => e.Principal)
                               ?? vendaPdv.Cliente?.Enderecos.FirstOrDefault();
            if (enderecoCliente != null)
            {
                logradouro = enderecoCliente.Logradouro;
                numero = enderecoCliente.Numero ?? numero;
                bairro = enderecoCliente.Bairro ?? bairro;
                municipio = enderecoCliente.Cidade;
                ufDestino = !string.IsNullOrWhiteSpace(enderecoCliente.Uf) ? enderecoCliente.Uf : ufDestino;
                cep = enderecoCliente.Cep;
                cMun = enderecoCliente.CodigoIbge?.ToString() ?? cMun;
            }

            foreach (var itemPdv in vendaPdv.Itens)
            {
                itensCalculo.Add(new CalculoItemInputDto
                {
                    ProdutoId = itemPdv.ProdutoId,
                    Codigo = itemPdv.Produto?.Codigo ?? itemPdv.CodigoProduto,
                    Descricao = itemPdv.Produto?.Nome ?? itemPdv.NomeProduto,
                    Ncm = itemPdv.Produto?.Ncm ?? "00000000",
                    Cfop = itemPdv.Produto?.Cfop ?? (ufDestino == empresa.Uf ? "5102" : "6102"),
                    UnidadeMedida = "UN",
                    Quantidade = itemPdv.Quantidade,
                    ValorUnitario = itemPdv.ValorUnitario,
                    Desconto = itemPdv.ValorDesconto,
                    Frete = 0,
                    Seguro = 0,
                    OutrasDespesas = 0,
                    OrigemMercadoria = 0
                });
            }

            // Rateia eventual desconto global da VendaPdv nos itens para que vNF e vPag batam na SEFAZ
            decimal somaDescontosItens = itensCalculo.Sum(i => i.Desconto);
            decimal descontoGlobalRestante = Math.Max(0m, Math.Round(vendaPdv.ValorDesconto - somaDescontosItens, 2));
            if (descontoGlobalRestante > 0 && itensCalculo.Count > 0)
            {
                var bases = itensCalculo
                    .Select(i => Math.Max(0m, Math.Round(i.Quantidade * i.ValorUnitario, 2) - i.Desconto))
                    .ToList();
                decimal somaBases = bases.Sum();
                if (somaBases > 0)
                {
                    decimal distribuido = 0m;
                    for (int idx = 0; idx < itensCalculo.Count; idx++)
                    {
                        decimal parcela = idx == itensCalculo.Count - 1
                            ? Math.Round(descontoGlobalRestante - distribuido, 2)
                            : Math.Round(descontoGlobalRestante * (bases[idx] / somaBases), 2);
                        parcela = Math.Min(bases[idx], Math.Max(0m, parcela));
                        itensCalculo[idx].Desconto = Math.Round(itensCalculo[idx].Desconto + parcela, 2);
                        distribuido = Math.Round(distribuido + parcela, 2);
                    }
                }
            }
        }
        else if (request.Itens.Any())
        {
            itensCalculo.AddRange(request.Itens);
        }
        else
        {
            throw new InvalidOperationException("A nota fiscal deve conter ao menos um item de produto.");
        }

        string cpfCnpjDigitos = new string(cpfCnpj.Where(char.IsDigit).ToArray());
        if (request.Modelo == ModeloDocumentoFiscal.NFe)
        {
            bool cpfCnpjInvalido = (cpfCnpjDigitos.Length != 11 && cpfCnpjDigitos.Length != 14)
                || cpfCnpjDigitos == "00000000000"
                || cpfCnpjDigitos == "00000000000000";
            if (cpfCnpjInvalido)
            {
                return new EmissaoFiscalResultDto
                {
                    Sucesso = false,
                    Mensagem = "Para emitir NF-e (modelo 55), selecione um Cliente com CPF ou CNPJ válido."
                };
            }
        }
        else if (string.IsNullOrWhiteSpace(cpfCnpj))
        {
            cpfCnpj = "00000000000";
        }

        if (string.IsNullOrWhiteSpace(razaoSocial))
        {
            razaoSocial = "CONSUMIDOR FINAL";
        }

        // 2. Calcular Tributos dos Itens
        var resultadoCalculo = await _calculoTributarioService.CalcularTributosAsync(
            empresaId,
            request.TipoOperacao,
            ufDestino,
            itensCalculo,
            cancellationToken);

        // 3. Montar Cabeçalho da Nota Fiscal
        int seriePadraoNfce = regime?.SerieNFCePadrao ?? 1;
        int serie = request.Modelo == ModeloDocumentoFiscal.NFe
            ? (regime?.SerieNFePadrao ?? 1)
            : (serieTerminalNfce is > 0 ? serieTerminalNfce.Value : seriePadraoNfce);

        int ultimoRegime = request.Modelo == ModeloDocumentoFiscal.NFe
            ? (regime?.UltimoNumeroNFe ?? 0)
            : (serie == seriePadraoNfce ? (regime?.UltimoNumeroNFCe ?? 0) : 0);

        int maxNumeroBanco = await _context.NotasFiscais
            .IgnoreQueryFilters()
            .Where(n => n.EmpresaId == empresaId && n.Modelo == request.Modelo && n.Serie == serie)
            .Select(n => (int?)n.Numero)
            .MaxAsync(cancellationToken) ?? 0;

        int proximoNumero = Math.Max(ultimoRegime, maxNumeroBanco) + 1;
        var dataEmissao = DateTime.UtcNow;
        int codigoNumerico = Random.Shared.Next(10000000, 99999999);
        string chaveInicial = _fiscalService.GerarChaveAcesso(
            string.IsNullOrWhiteSpace(empresa.Uf) ? "SP" : empresa.Uf,
            dataEmissao,
            empresa.Cnpj ?? string.Empty,
            (int)request.Modelo,
            serie,
            proximoNumero,
            (int)TipoEmissaoFiscal.Normal,
            codigoNumerico);

        var notaFiscal = new NotaFiscal
        {
            EmpresaId = empresaId,
            ChaveAcesso = chaveInicial,
            Modelo = request.Modelo,
            Serie = serie,
            Numero = proximoNumero,
            NaturezaOperacao = request.NaturezaOperacao,
            TipoOperacao = request.TipoOperacao,
            TipoEmissao = TipoEmissaoFiscal.Normal,
            Ambiente = regime?.Ambiente ?? AmbienteFiscal.Homologacao,
            Status = StatusNotaFiscal.Rascunho,
            DataEmissao = dataEmissao,
            DataSaidaEntrada = dataEmissao,

            ClienteId = clienteId,
            FornecedorId = request.FornecedorId,
            DestinatarioCpfCnpj = cpfCnpj,
            DestinatarioRazaoSocial = razaoSocial,
            DestinatarioInscricaoEstadual = ie,
            DestinatarioEmail = email,
            DestinatarioTelefone = telefone,
            DestinatarioLogradouro = logradouro,
            DestinatarioNumero = numero,
            DestinatarioComplemento = complemento,
            DestinatarioBairro = bairro,
            DestinatarioMunicipio = municipio,
            DestinatarioCodigoIbgeMunicipio = cMun,
            DestinatarioUf = ufDestino,
            DestinatarioCep = cep,

            PedidoVendaId = request.PedidoVendaId,
            FaturamentoId = faturamentoId,
            EntradaMercadoriaId = request.EntradaMercadoriaId,
            VendaPdvId = request.VendaPdvId,

            // Totais
            ValorProdutos = resultadoCalculo.ValorProdutos,
            ValorFrete = resultadoCalculo.ValorFrete,
            ValorSeguro = resultadoCalculo.ValorSeguro,
            ValorDesconto = resultadoCalculo.ValorDesconto,
            ValorOutrasDespesas = resultadoCalculo.ValorOutrasDespesas,
            ValorTotalNota = resultadoCalculo.ValorTotalNota,

            BaseCalculoIcms = resultadoCalculo.BaseCalculoIcms,
            ValorIcms = resultadoCalculo.ValorIcms,
            BaseCalculoIcmsSt = resultadoCalculo.BaseCalculoIcmsSt,
            ValorIcmsSt = resultadoCalculo.ValorIcmsSt,

            ValorPis = resultadoCalculo.ValorPis,
            ValorCofins = resultadoCalculo.ValorCofins,
            ValorIpi = resultadoCalculo.ValorIpi,
            ValorIbs = resultadoCalculo.ValorIbs,
            ValorCbs = resultadoCalculo.ValorCbs,
            ValorAproximadoTributos = resultadoCalculo.ValorAproximadoTributos,

            InformacoesComplementares = string.IsNullOrWhiteSpace(request.InformacoesComplementares)
                ? resultadoCalculo.InformacoesComplementaresSugeridas
                : $"{request.InformacoesComplementares} {resultadoCalculo.InformacoesComplementaresSugeridas}".Trim(),

            Ativo = true
        };

        // 4. Adicionar Itens calculados
        foreach (var itemCalc in resultadoCalculo.Itens)
        {
            notaFiscal.Itens.Add(new NotaFiscalItem
            {
                EmpresaId = empresaId,
                NumeroItem = itemCalc.NumeroItem,
                ProdutoId = itemCalc.ProdutoId,
                CodigoProduto = itemCalc.CodigoProduto,
                DescricaoProduto = itemCalc.DescricaoProduto,
                Ncm = itemCalc.Ncm,
                Cfop = itemCalc.Cfop,
                UnidadeMedida = itemCalc.UnidadeMedida,
                Quantidade = itemCalc.Quantidade,
                ValorUnitario = itemCalc.ValorUnitario,
                ValorTotalBruto = itemCalc.ValorTotalBruto,
                ValorDesconto = itemCalc.ValorDesconto,
                ValorFrete = itemCalc.ValorFrete,
                ValorSeguro = itemCalc.ValorSeguro,
                ValorOutrasDespesas = itemCalc.ValorOutrasDespesas,
                ValorTotalLiquido = itemCalc.ValorTotalLiquido,

                OrigemMercadoria = itemCalc.OrigemMercadoria,
                CstIcms = itemCalc.CstIcms,
                Csosn = itemCalc.Csosn,
                BaseCalculoIcms = itemCalc.BaseCalculoIcms,
                AliquotaIcms = itemCalc.AliquotaIcms,
                ValorIcms = itemCalc.ValorIcms,
                PercentualReducaoBaseIcms = itemCalc.PercentualReducaoBaseIcms,

                BaseCalculoIcmsSt = itemCalc.BaseCalculoIcmsSt,
                AliquotaIcmsSt = itemCalc.AliquotaIcmsSt,
                ValorIcmsSt = itemCalc.ValorIcmsSt,
                PercentualMvaSt = itemCalc.PercentualMvaSt,

                CstPis = itemCalc.CstPis,
                BaseCalculoPis = itemCalc.BaseCalculoPis,
                AliquotaPis = itemCalc.AliquotaPis,
                ValorPis = itemCalc.ValorPis,

                CstCofins = itemCalc.CstCofins,
                BaseCalculoCofins = itemCalc.BaseCalculoCofins,
                AliquotaCofins = itemCalc.AliquotaCofins,
                ValorCofins = itemCalc.ValorCofins,

                CstIpi = itemCalc.CstIpi,
                BaseCalculoIpi = itemCalc.BaseCalculoIpi,
                AliquotaIpi = itemCalc.AliquotaIpi,
                ValorIpi = itemCalc.ValorIpi,

                AliquotaIbs = itemCalc.AliquotaIbs,
                ValorIbs = itemCalc.ValorIbs,
                AliquotaCbs = itemCalc.AliquotaCbs,
                ValorCbs = itemCalc.ValorCbs,
                ValorAproximadoTributos = itemCalc.ValorAproximadoTributos,

                Ativo = true
            });
        }

        _context.NotasFiscais.Add(notaFiscal);
        await _context.SaveChangesAsync(cancellationToken);

        // 5. Transmitir e Homologar se solicitado
        if (request.TransmitirImediatamente)
        {
            var result = await _fiscalService.TransmitirNotaFiscalAsync(notaFiscal, cancellationToken);
            if (!result.Sucesso && result.CodigoErro == "DESTINATARIO_INCOMPLETO")
            {
                _context.NotasFiscais.Remove(notaFiscal);
                await _context.SaveChangesAsync(cancellationToken);
                result.NotaFiscalId = 0;
                result.ClienteId ??= clienteId;
            }
            return result;
        }

        return new EmissaoFiscalResultDto
        {
            Sucesso = true,
            Mensagem = "Nota fiscal salva como rascunho com sucesso. Pronta para conferência e emissão.",
            NotaFiscalId = notaFiscal.Id,
            ChaveAcesso = notaFiscal.ChaveAcesso,
            CodigoStatus = 0,
            MotivoStatus = "Rascunho criado"
        };
    }
}
