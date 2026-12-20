using System.Globalization;
using ERP.Application.Common.Interfaces;
using ERP.Domain.Core.Entities.Marketplaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Unit = QuestPDF.Infrastructure.Unit;

namespace ERP.Application.Marketplaces.Queries;

/// <summary>
/// Gera Lista de Separação (Picking) em PDF A4 híbrida:
/// Seção 1 consolidada por produto (ordenada por localização -> SKU -> nome)
/// e Seção 2 detalhada pedido a pedido para montagem das caixas.
/// </summary>
public record GerarPickingListPdfQuery(IReadOnlyList<int> PedidoVendaIds) : IRequest<byte[]>;

public class GerarPickingListPdfQueryHandler : IRequestHandler<GerarPickingListPdfQuery, byte[]>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _currentEmpresaService;

    public GerarPickingListPdfQueryHandler(
        IApplicationDbContext context,
        ICurrentEmpresaService currentEmpresaService)
    {
        _context = context;
        _currentEmpresaService = currentEmpresaService;
    }

    public async Task<byte[]> Handle(GerarPickingListPdfQuery request, CancellationToken cancellationToken)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        int empresaId = _currentEmpresaService.EmpresaId
            ?? throw new InvalidOperationException("Empresa ativa não identificada.");

        var ids = request.PedidoVendaIds
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (ids.Count == 0)
            throw new InvalidOperationException("Selecione ao menos um pedido importado para gerar a Lista de Separação.");

        var empresa = await _context.Empresas.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken)
            ?? throw new InvalidOperationException("Empresa ativa não encontrada.");

        var registros = await _context.PedidosMarketplaceImportados
            .AsNoTracking()
            .Include(i => i.NotaFiscal)
            .Include(i => i.PedidoVenda)
                .ThenInclude(p => p!.Cliente)
                    .ThenInclude(c => c!.Enderecos)
            .Include(i => i.PedidoVenda)
                .ThenInclude(p => p!.Itens)
                    .ThenInclude(it => it.Produto)
            .Where(i => i.EmpresaId == empresaId && ids.Contains(i.PedidoVendaId) && i.PedidoVenda != null)
            .OrderBy(i => i.ImportadoEm)
            .ToListAsync(cancellationToken);

        if (registros.Count == 0)
            throw new KeyNotFoundException("Nenhum pedido marketplace importado encontrado para os IDs selecionados.");

        var culture = new CultureInfo("pt-BR");
        var emitidoEm = DateTime.Now;

        var consolidado = registros
            .SelectMany(r => r.PedidoVenda!.Itens.Select(it => new
            {
                Registro = r,
                Item = it,
                ChaveProduto = it.ProdutoId.HasValue
                    ? $"P:{it.ProdutoId.Value}"
                    : $"D:{(it.Descricao ?? string.Empty).Trim().ToUpperInvariant()}"
            }))
            .GroupBy(x => x.ChaveProduto)
            .Select(g =>
            {
                var first = g.First().Item;
                var prod = first.Produto;
                var sku = prod?.Codigo ?? string.Empty;
                var ean = prod?.CodigoBarras ?? string.Empty;
                var localizacao = prod?.LocalizacaoEstoque ?? string.Empty;
                var descricao = prod?.Nome ?? first.Descricao ?? "Item sem descrição";
                var qtdTotal = g.Sum(x => x.Item.Quantidade);
                var pedidosRef = g
                    .GroupBy(x => x.Registro.ExternalOrderId)
                    .Select(pg => $"#{pg.Key} ({pg.Sum(v => v.Item.Quantidade).ToString("0.###", culture)})")
                    .ToList();

                return new ItemConsolidadoPicking(
                    localizacao,
                    sku,
                    ean,
                    descricao,
                    qtdTotal,
                    string.Join(", ", pedidosRef));
            })
            .OrderBy(i => string.IsNullOrWhiteSpace(i.Localizacao) ? 1 : 0)
            .ThenBy(i => i.Localizacao, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => string.IsNullOrWhiteSpace(i.Sku) ? 1 : 0)
            .ThenBy(i => i.Sku, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Descricao, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totalUnidades = consolidado.Sum(i => i.QuantidadeTotal);

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(10, Unit.Millimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Arial").FontColor(Colors.Black));

                page.Header().Column(h =>
                {
                    h.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("LISTA DE SEPARAÇÃO (PICKING)").Bold().FontSize(13);
                            c.Item().Text(empresa.RazaoSocial).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        });
                        row.ConstantItem(65, Unit.Millimetre).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text($"Emitido em: {emitidoEm:dd/MM/yyyy HH:mm}").FontSize(7.5f);
                            c.Item().AlignRight().Text($"Pedidos: {registros.Count}  |  SKUs: {consolidado.Count}  |  Un.: {totalUnidades.ToString("0.###", culture)}")
                                .Bold().FontSize(7.5f);
                        });
                    });
                    h.Item().PaddingTop(3).LineHorizontal(1).LineColor(Colors.Grey.Darken1);
                });

                page.Content().PaddingTop(6).Column(col =>
                {
                    // SEÇÃO 1: RESUMO CONSOLIDADO POR PRODUTO
                    col.Item().Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(5)
                        .Text("1. RESUMO CONSOLIDADO POR PRODUTO (RETIRADA NO ESTOQUE)")
                        .Bold().FontSize(9);

                    col.Item().PaddingTop(3).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(7, Unit.Millimetre);   // Check
                            cols.ConstantColumn(28, Unit.Millimetre);  // Localização
                            cols.ConstantColumn(30, Unit.Millimetre);  // SKU / EAN
                            cols.RelativeColumn(3);                    // Produto
                            cols.ConstantColumn(16, Unit.Millimetre);  // Qtd
                            cols.RelativeColumn(2);                    // Pedidos
                        });

                        table.Header(th =>
                        {
                            th.Cell().BorderBottom(1).BorderColor(Colors.Black).Padding(2).AlignCenter().Text("[ ]").Bold().FontSize(7);
                            th.Cell().BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("LOCALIZAÇÃO").Bold().FontSize(7);
                            th.Cell().BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("SKU / EAN").Bold().FontSize(7);
                            th.Cell().BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("PRODUTO").Bold().FontSize(7);
                            th.Cell().BorderBottom(1).BorderColor(Colors.Black).Padding(2).AlignRight().Text("QTD TOTAL").Bold().FontSize(7);
                            th.Cell().BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("PEDIDOS").Bold().FontSize(7);
                        });

                        foreach (var item in consolidado)
                        {
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(2).AlignCenter().AlignMiddle()
                                .Element(e => e.Width(10).Height(10).Border(0.8f).BorderColor(Colors.Black));

                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(2).AlignMiddle()
                                .Text(string.IsNullOrWhiteSpace(item.Localizacao) ? "-" : item.Localizacao)
                                .Bold().FontSize(7.5f);

                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(2).AlignMiddle().Column(c =>
                            {
                                c.Item().Text(string.IsNullOrWhiteSpace(item.Sku) ? "-" : item.Sku).FontSize(7.2f).Bold();
                                if (!string.IsNullOrWhiteSpace(item.Ean))
                                    c.Item().Text(item.Ean).FontSize(6).FontColor(Colors.Grey.Darken1);
                            });

                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(2).AlignMiddle()
                                .Text(item.Descricao).FontSize(7.5f);

                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(2).AlignRight().AlignMiddle()
                                .Text(item.QuantidadeTotal.ToString("0.###", culture)).Bold().FontSize(9.5f);

                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(2).AlignMiddle()
                                .Text(item.PedidosRef).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                        }
                    });

                    // SEÇÃO 2: DETALHAMENTO PEDIDO A PEDIDO
                    col.Item().PageBreak();

                    col.Item().Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(5)
                        .Text("2. DETALHAMENTO POR PEDIDO (MONTAGEM DAS CAIXAS)")
                        .Bold().FontSize(9);

                    foreach (var reg in registros)
                    {
                        var pedido = reg.PedidoVenda!;
                        var endereco = pedido.Cliente?.Enderecos?.FirstOrDefault(e => e.Principal)
                                       ?? pedido.Cliente?.Enderecos?.FirstOrDefault();
                        var cidadeUf = reg.NotaFiscal != null && !string.IsNullOrWhiteSpace(reg.NotaFiscal.DestinatarioMunicipio)
                            ? $"{reg.NotaFiscal.DestinatarioMunicipio}/{reg.NotaFiscal.DestinatarioUf}"
                            : endereco != null
                                ? $"{endereco.Cidade}/{endereco.Uf}"
                                : "-";

                        var nfeTexto = reg.NotaFiscal != null
                            ? $"NF-e #{reg.NotaFiscal.Numero} ({reg.NotaFiscal.Status})"
                            : "Sem NF-e";

                        var itensPedido = pedido.Itens
                            .Select(it => new
                            {
                                Localizacao = it.Produto?.LocalizacaoEstoque ?? string.Empty,
                                Sku = it.Produto?.Codigo ?? string.Empty,
                                Ean = it.Produto?.CodigoBarras ?? string.Empty,
                                Descricao = it.Produto?.Nome ?? it.Descricao ?? "Item sem descrição",
                                Quantidade = it.Quantidade
                            })
                            .OrderBy(i => string.IsNullOrWhiteSpace(i.Localizacao) ? 1 : 0)
                            .ThenBy(i => i.Localizacao, StringComparer.OrdinalIgnoreCase)
                            .ThenBy(i => i.Sku, StringComparer.OrdinalIgnoreCase)
                            .ThenBy(i => i.Descricao, StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        col.Item().PaddingTop(7).ShowEntire().Border(0.8f).BorderColor(Colors.Grey.Darken1).Column(card =>
                        {
                            card.Item().Background(Colors.Grey.Lighten4).BorderBottom(0.5f).BorderColor(Colors.Grey.Medium)
                                .Padding(4).Row(r =>
                                {
                                    r.RelativeItem().Text(t =>
                                    {
                                        t.Span($"{reg.Channel} #{reg.ExternalOrderId}").Bold().FontSize(9);
                                        t.Span($"   |   ERP: {pedido.Numero}").FontSize(8);
                                        t.Span($"   |   {nfeTexto}").FontSize(8);
                                    });
                                    r.ConstantItem(55, Unit.Millimetre).AlignRight()
                                        .Text($"Transp.: {reg.Transportadora ?? "-"}").FontSize(7.5f).Bold();
                                });

                            card.Item().PaddingHorizontal(4).PaddingVertical(2).Row(r =>
                            {
                                r.RelativeItem().Text(t =>
                                {
                                    t.Span("Destinatário: ").Bold().FontSize(7.5f);
                                    t.Span(pedido.Cliente?.Nome ?? reg.NotaFiscal?.DestinatarioRazaoSocial ?? "-").FontSize(7.5f);
                                    t.Span($"   |   {cidadeUf}").FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                                });
                                r.ConstantItem(35, Unit.Millimetre).AlignRight()
                                    .Text(pedido.DataPedido.ToLocalTime().ToString("dd/MM/yyyy HH:mm")).FontSize(7).FontColor(Colors.Grey.Darken1);
                            });

                            if (reg.AlertaCancelamentoPendente)
                            {
                                card.Item().Background(Colors.Red.Lighten4).PaddingHorizontal(4).PaddingVertical(2)
                                    .Text($"ALERTA DE CANCELAMENTO: {reg.MotivoAlerta ?? "Verificar no canal antes de despachar!"}")
                                    .Bold().FontSize(7).FontColor(Colors.Red.Darken3);
                            }
                            else if (reg.PossuiItensSemVinculo)
                            {
                                card.Item().Background(Colors.Orange.Lighten4).PaddingHorizontal(4).PaddingVertical(2)
                                    .Text("ATENÇÃO: Este pedido possui item(ns) sem vínculo no cadastro de Produtos do ERP.")
                                    .Bold().FontSize(7).FontColor(Colors.Orange.Darken4);
                            }

                            card.Item().Padding(3).Table(t =>
                            {
                                t.ColumnsDefinition(cols =>
                                {
                                    cols.ConstantColumn(7, Unit.Millimetre);
                                    cols.ConstantColumn(28, Unit.Millimetre);
                                    cols.ConstantColumn(32, Unit.Millimetre);
                                    cols.RelativeColumn();
                                    cols.ConstantColumn(16, Unit.Millimetre);
                                });

                                t.Header(th =>
                                {
                                    th.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Padding(1).AlignCenter().Text("[ ]").Bold().FontSize(6.5f);
                                    th.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Padding(1).Text("LOCALIZAÇÃO").Bold().FontSize(6.5f);
                                    th.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Padding(1).Text("SKU / EAN").Bold().FontSize(6.5f);
                                    th.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Padding(1).Text("PRODUTO").Bold().FontSize(6.5f);
                                    th.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Padding(1).AlignRight().Text("QTD").Bold().FontSize(6.5f);
                                });

                                foreach (var it in itensPedido)
                                {
                                    t.Cell().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(2).AlignCenter().AlignMiddle()
                                        .Element(e => e.Width(9).Height(9).Border(0.7f).BorderColor(Colors.Black));

                                    t.Cell().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(2).AlignMiddle()
                                        .Text(string.IsNullOrWhiteSpace(it.Localizacao) ? "-" : it.Localizacao).FontSize(7);

                                    t.Cell().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(2).AlignMiddle()
                                        .Text(string.IsNullOrWhiteSpace(it.Ean)
                                            ? (string.IsNullOrWhiteSpace(it.Sku) ? "-" : it.Sku)
                                            : $"{(string.IsNullOrWhiteSpace(it.Sku) ? "-" : it.Sku)} / {it.Ean}")
                                        .FontSize(6.5f);

                                    t.Cell().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(2).AlignMiddle()
                                        .Text(it.Descricao).FontSize(7.2f);

                                    t.Cell().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(2).AlignRight().AlignMiddle()
                                        .Text(it.Quantidade.ToString("0.###", culture)).Bold().FontSize(8.5f);
                                }
                            });

                            card.Item().BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingHorizontal(4).PaddingVertical(2)
                                .AlignRight()
                                .Text($"Total de itens: {itensPedido.Count}   |   Total de unidades: {itensPedido.Sum(i => i.Quantidade).ToString("0.###", culture)}")
                                .Bold().FontSize(7);
                        });
                    }
                });

                page.Footer().Row(r =>
                {
                    r.RelativeItem().Text($"ERP MultiEmpresa — Picking emitido em {emitidoEm:dd/MM/yyyy HH:mm}").FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                    r.RelativeItem().AlignRight().Text(t =>
                    {
                        t.Span("Página ").FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                        t.CurrentPageNumber().FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                        t.Span(" de ").FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                        t.TotalPages().FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                    });
                });
            });
        });

        return doc.GeneratePdf();
    }

    private sealed record ItemConsolidadoPicking(
        string Localizacao,
        string Sku,
        string Ean,
        string Descricao,
        decimal QuantidadeTotal,
        string PedidosRef);
}
