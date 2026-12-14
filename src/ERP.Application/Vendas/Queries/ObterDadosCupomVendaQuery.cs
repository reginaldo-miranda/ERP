using System.Xml.Linq;
using ERP.Application.Common.Interfaces;
using ERP.Domain.Core.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace ERP.Application.Vendas.Queries;

public enum TipoOrigemCupomVenda
{
    Orcamento = 1,
    PedidoVenda = 2
}

public class CupomVendaItemDto
{
    public string? Codigo { get; set; }
    public string Descricao { get; set; } = string.Empty;
    public decimal Quantidade { get; set; }
    public decimal ValorUnitario { get; set; }
    public decimal ValorDesconto { get; set; }
    public decimal Total { get; set; }
}

public class CupomVendaDto
{
    public TipoOrigemCupomVenda TipoOrigem { get; set; }
    public int Id { get; set; }
    public string Numero { get; set; } = string.Empty;
    public DateTime Data { get; set; }
    public DateTime? DataValidade { get; set; }
    public string StatusTexto { get; set; } = string.Empty;
    public bool PodeEmitirFiscal { get; set; }

    public string? EmpresaNome { get; set; }
    public string? EmpresaCnpj { get; set; }
    public string? EmpresaInscricaoEstadual { get; set; }
    public string? EmpresaEndereco { get; set; }

    public string ClienteNome { get; set; } = string.Empty;
    public string? ClienteCpfCnpj { get; set; }
    public string? VendedorNome { get; set; }
    public string? FormaPagamentoNome { get; set; }
    public int NumeroParcelas { get; set; }
    public string? Observacao { get; set; }

    public decimal ValorBruto { get; set; }
    public decimal ValorDesconto { get; set; }
    public decimal ValorTotal { get; set; }

    public List<CupomVendaItemDto> Itens { get; set; } = new();

    // Dados Fiscais (para Pedidos de Venda)
    public int? NotaFiscalId { get; set; }
    public ModeloDocumentoFiscal? NotaFiscalModelo { get; set; }
    public StatusNotaFiscal? NotaFiscalStatus { get; set; }
    public int? NotaFiscalNumero { get; set; }
    public int? NotaFiscalSerie { get; set; }
    public string? NotaFiscalChaveAcesso { get; set; }
    public string? NotaFiscalProtocolo { get; set; }
    public DateTime? NotaFiscalDataAutorizacao { get; set; }
    public AmbienteFiscal? NotaFiscalAmbiente { get; set; }
    public decimal NotaFiscalValorAproximadoTributos { get; set; }
    public string? NotaFiscalMotivo { get; set; }
    public string? NotaFiscalQrCodeUrl { get; set; }
    public string? NotaFiscalUrlChave { get; set; }
    public string? NotaFiscalQrCodeBase64 { get; set; }
}

public record ObterDadosCupomVendaQuery(int? OrcamentoId = null, int? PedidoVendaId = null) : IRequest<CupomVendaDto?>;

public class ObterDadosCupomVendaQueryHandler : IRequestHandler<ObterDadosCupomVendaQuery, CupomVendaDto?>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _currentEmpresaService;

    public ObterDadosCupomVendaQueryHandler(
        IApplicationDbContext context,
        ICurrentEmpresaService currentEmpresaService)
    {
        _context = context;
        _currentEmpresaService = currentEmpresaService;
    }

    public async Task<CupomVendaDto?> Handle(ObterDadosCupomVendaQuery request, CancellationToken cancellationToken)
    {
        CupomVendaDto? dto = null;
        int empresaId = _currentEmpresaService.EmpresaId ?? 0;

        if (request.OrcamentoId.HasValue && request.OrcamentoId.Value > 0)
        {
            var orc = await _context.Orcamentos
                .AsNoTracking()
                .Include(o => o.Cliente)
                .Include(o => o.Itens)
                    .ThenInclude(i => i.Produto)
                .Include(o => o.Itens)
                    .ThenInclude(i => i.Servico)
                .FirstOrDefaultAsync(o => o.Id == request.OrcamentoId.Value, cancellationToken);

            if (orc == null) return null;
            if (empresaId <= 0) empresaId = orc.EmpresaId;

            var hoje = DateTime.UtcNow.Date;
            var statusTexto = orc.Status == StatusOrcamento.Aberto && orc.DataValidade.Date < hoje
                ? "Expirado"
                : orc.Status.ToString();

            dto = new CupomVendaDto
            {
                TipoOrigem = TipoOrigemCupomVenda.Orcamento,
                Id = orc.Id,
                Numero = orc.Numero,
                Data = orc.DataOrcamento,
                DataValidade = orc.DataValidade,
                StatusTexto = statusTexto,
                PodeEmitirFiscal = false,
                ClienteNome = orc.Cliente?.Nome ?? "CONSUMIDOR",
                ClienteCpfCnpj = orc.Cliente?.CpfCnpj,
                VendedorNome = orc.VendedorNome,
                Observacao = orc.Observacao,
                ValorBruto = orc.ValorBruto,
                ValorDesconto = orc.ValorDesconto,
                ValorTotal = orc.ValorTotal,
                Itens = orc.Itens.Select(i => new CupomVendaItemDto
                {
                    Codigo = i.Produto?.Codigo ?? i.Servico?.Codigo,
                    Descricao = !string.IsNullOrWhiteSpace(i.Descricao)
                        ? i.Descricao
                        : i.Produto?.Nome ?? i.Servico?.Nome ?? "Item",
                    Quantidade = i.Quantidade,
                    ValorUnitario = i.PrecoUnitario,
                    ValorDesconto = i.ValorDesconto,
                    Total = i.SubTotal
                }).ToList()
            };
        }
        else if (request.PedidoVendaId.HasValue && request.PedidoVendaId.Value > 0)
        {
            var pedido = await _context.PedidosVenda
                .AsNoTracking()
                .Include(p => p.Cliente)
                .Include(p => p.FormaPagamento)
                .Include(p => p.Itens)
                    .ThenInclude(i => i.Produto)
                .Include(p => p.Itens)
                    .ThenInclude(i => i.Servico)
                .FirstOrDefaultAsync(p => p.Id == request.PedidoVendaId.Value, cancellationToken);

            if (pedido == null) return null;
            if (empresaId <= 0) empresaId = pedido.EmpresaId;

            dto = new CupomVendaDto
            {
                TipoOrigem = TipoOrigemCupomVenda.PedidoVenda,
                Id = pedido.Id,
                Numero = pedido.Numero,
                Data = pedido.DataPedido,
                StatusTexto = pedido.Status.ToString(),
                PodeEmitirFiscal = pedido.Status == StatusPedidoVenda.Faturado,
                ClienteNome = pedido.Cliente?.Nome ?? "CONSUMIDOR",
                ClienteCpfCnpj = pedido.Cliente?.CpfCnpj,
                VendedorNome = pedido.VendedorNome,
                FormaPagamentoNome = pedido.FormaPagamento?.Nome,
                NumeroParcelas = pedido.NumeroParcelas,
                Observacao = pedido.Observacao,
                ValorBruto = pedido.ValorBruto,
                ValorDesconto = pedido.ValorDesconto,
                ValorTotal = pedido.ValorTotal,
                Itens = pedido.Itens.Select(i => new CupomVendaItemDto
                {
                    Codigo = i.Produto?.Codigo ?? i.Servico?.Codigo,
                    Descricao = !string.IsNullOrWhiteSpace(i.Descricao)
                        ? i.Descricao
                        : i.Produto?.Nome ?? i.Servico?.Nome ?? "Item",
                    Quantidade = i.Quantidade,
                    ValorUnitario = i.PrecoUnitario,
                    ValorDesconto = i.ValorDesconto,
                    Total = i.SubTotal
                }).ToList()
            };

            var nf = await _context.NotasFiscais
                .AsNoTracking()
                .Where(n => n.EmpresaId == empresaId && n.PedidoVendaId == pedido.Id)
                .OrderByDescending(n => n.Id)
                .Select(n => new
                {
                    n.Id,
                    n.Modelo,
                    n.Status,
                    n.Numero,
                    n.Serie,
                    n.ChaveAcesso,
                    n.ProtocoloAutorizacao,
                    n.DataAutorizacao,
                    n.Ambiente,
                    n.ValorAproximadoTributos,
                    n.MotivoStatusSefaz
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (nf != null)
            {
                dto.NotaFiscalId = nf.Id;
                dto.NotaFiscalModelo = nf.Modelo;
                dto.NotaFiscalStatus = nf.Status;
                dto.NotaFiscalNumero = nf.Numero;
                dto.NotaFiscalSerie = nf.Serie;
                dto.NotaFiscalChaveAcesso = nf.ChaveAcesso;
                dto.NotaFiscalProtocolo = nf.ProtocoloAutorizacao;
                dto.NotaFiscalDataAutorizacao = nf.DataAutorizacao;
                dto.NotaFiscalAmbiente = nf.Ambiente;
                dto.NotaFiscalValorAproximadoTributos = nf.ValorAproximadoTributos;
                dto.NotaFiscalMotivo = nf.MotivoStatusSefaz;

                var xmlConteudo = await _context.XmlNotasFiscais
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .Where(x => x.NotaFiscalId == nf.Id)
                    .OrderByDescending(x => x.Id)
                    .Select(x => x.XmlConteudo)
                    .FirstOrDefaultAsync(cancellationToken);

                if (!string.IsNullOrWhiteSpace(xmlConteudo))
                {
                    var (qrUrl, urlChave) = ExtrairDadosQrCodeXml(xmlConteudo);
                    dto.NotaFiscalQrCodeUrl = qrUrl;
                    dto.NotaFiscalUrlChave = urlChave;
                    if (!string.IsNullOrWhiteSpace(qrUrl))
                    {
                        dto.NotaFiscalQrCodeBase64 = GerarQrCodePngBase64(qrUrl);
                    }
                }
            }
        }

        if (dto == null) return null;

        var empresa = await _context.Empresas
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(e => e.Id == empresaId)
            .Select(e => new
            {
                e.RazaoSocial,
                e.NomeFantasia,
                e.Cnpj,
                e.InscricaoEstadual,
                e.Logradouro,
                e.Numero,
                e.Bairro,
                e.Cidade,
                e.Uf,
                e.Cep
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (empresa != null)
        {
            dto.EmpresaNome = string.IsNullOrWhiteSpace(empresa.NomeFantasia) ? empresa.RazaoSocial : empresa.NomeFantasia;
            dto.EmpresaCnpj = empresa.Cnpj;
            dto.EmpresaInscricaoEstadual = empresa.InscricaoEstadual;
            var partesEnd = new[]
            {
                string.IsNullOrWhiteSpace(empresa.Logradouro) ? null : $"{empresa.Logradouro}, {empresa.Numero}",
                empresa.Bairro,
                string.IsNullOrWhiteSpace(empresa.Cidade) ? null : $"{empresa.Cidade}/{empresa.Uf}",
                string.IsNullOrWhiteSpace(empresa.Cep) ? null : $"CEP {empresa.Cep}"
            }.Where(p => !string.IsNullOrWhiteSpace(p));
            dto.EmpresaEndereco = string.Join(" - ", partesEnd);
        }

        return dto;
    }

    private static (string? QrCodeUrl, string? UrlChave) ExtrairDadosQrCodeXml(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var qr = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "qrCode")?.Value?.Trim();
            var urlChave = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "urlChave")?.Value?.Trim();
            return (qr, urlChave);
        }
        catch
        {
            return (null, null);
        }
    }

    private static string? GerarQrCodePngBase64(string conteudo)
    {
        try
        {
            using var qrGenerator = new QRCodeGenerator();
            using var qrData = qrGenerator.CreateQrCode(conteudo, QRCodeGenerator.ECCLevel.M);
            using var qrCode = new PngByteQRCode(qrData);
            var bytes = qrCode.GetGraphic(6);
            return $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
        }
        catch
        {
            return null;
        }
    }
}
