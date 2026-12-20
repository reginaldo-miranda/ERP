using System.Globalization;
using ERP.Application.Common.Interfaces;
using ERP.Application.Fiscal.Common;
using ERP.Domain.Core.Entities;
using ERP.Domain.Core.Entities.Fiscal;
using ERP.Domain.Core.Entities.Marketplaces;
using ERP.Domain.Core.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Unit = QuestPDF.Infrastructure.Unit;

namespace ERP.Application.Fiscal.Queries;

/// <summary>
/// Gera DANFE Simplificada - Etiqueta (100x150 mm, padrão NT 2020.004) para uma ou mais NF-e (1 etiqueta por página).
/// </summary>
public record GerarDanfeSimplificadaPdfQuery(IReadOnlyList<int> NotaFiscalIds) : IRequest<byte[]>;

public class GerarDanfeSimplificadaPdfQueryHandler : IRequestHandler<GerarDanfeSimplificadaPdfQuery, byte[]>
{
    private const int MaxItensPorEtiqueta = 6;

    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _currentEmpresaService;

    public GerarDanfeSimplificadaPdfQueryHandler(
        IApplicationDbContext context,
        ICurrentEmpresaService currentEmpresaService)
    {
        _context = context;
        _currentEmpresaService = currentEmpresaService;
    }

    public async Task<byte[]> Handle(GerarDanfeSimplificadaPdfQuery request, CancellationToken cancellationToken)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        int empresaId = _currentEmpresaService.EmpresaId
            ?? throw new InvalidOperationException("Empresa ativa não identificada.");

        var idsOrdenados = request.NotaFiscalIds
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (idsOrdenados.Count == 0)
            throw new InvalidOperationException("Nenhuma Nota Fiscal informada para impressão.");

        var empresa = await _context.Empresas.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == empresaId, cancellationToken)
            ?? throw new InvalidOperationException("Empresa emitente não encontrada.");

        var notasCarregadas = await _context.NotasFiscais.AsNoTracking()
            .Include(n => n.Itens)
            .Include(n => n.PedidoVenda)
            .Where(n => n.EmpresaId == empresaId && idsOrdenados.Contains(n.Id))
            .ToListAsync(cancellationToken);

        var notasPorId = notasCarregadas.ToDictionary(n => n.Id);
        var notas = idsOrdenados
            .Where(notasPorId.ContainsKey)
            .Select(id => notasPorId[id])
            .ToList();

        if (notas.Count == 0)
            throw new KeyNotFoundException("Nenhuma das Notas Fiscais selecionadas foi encontrada.");

        var pedidoVendaIds = notas
            .Where(n => n.PedidoVendaId.HasValue)
            .Select(n => n.PedidoVendaId!.Value)
            .Distinct()
            .ToList();

        var marketplacePorPedido = pedidoVendaIds.Count > 0
            ? (await _context.PedidosMarketplaceImportados.AsNoTracking()
                .Where(p => p.EmpresaId == empresaId && pedidoVendaIds.Contains(p.PedidoVendaId))
                .ToListAsync(cancellationToken))
                .GroupBy(p => p.PedidoVendaId)
                .ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<int, PedidoMarketplaceImportado>();

        var culture = new CultureInfo("pt-BR");

        var doc = Document.Create(container =>
        {
            foreach (var nf in notas)
            {
                marketplacePorPedido.TryGetValue(nf.PedidoVendaId ?? -1, out var imp);
                RenderizarEtiqueta(container, nf, empresa, imp, culture);
            }
        });

        return doc.GeneratePdf();
    }

    private static void RenderizarEtiqueta(
        IDocumentContainer container,
        NotaFiscal nf,
        Empresa emp,
        PedidoMarketplaceImportado? imp,
        CultureInfo culture)
    {
        var chaveLimpa = new string((nf.ChaveAcesso ?? string.Empty).Where(char.IsDigit).ToArray());
        var chaveFormatada = FormatarChaveAcesso(chaveLimpa);
        string? barcodeSvg = null;
        if (chaveLimpa.Length == 44)
        {
            try
            {
                barcodeSvg = Code128SvgGenerator.GenerateSvg(chaveLimpa, moduleWidth: 2, height: 60);
            }
            catch
            {
                barcodeSvg = null;
            }
        }

        container.Page(page =>
        {
            page.Size(100, 150, Unit.Millimetre);
            page.Margin(3, Unit.Millimetre);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontSize(7).FontFamily("Arial").FontColor(Colors.Black));

            page.Content().Border(1).BorderColor(Colors.Black).Column(col =>
            {
                // Faixa de homologação
                if (nf.Ambiente == AmbienteFiscal.Homologacao)
                {
                    col.Item().Background(Colors.Grey.Lighten2).PaddingVertical(2).PaddingHorizontal(3)
                        .AlignCenter()
                        .Text("AMBIENTE DE HOMOLOGAÇÃO - SEM VALOR FISCAL")
                        .Bold().FontSize(6.5f);
                }

                // Cabeçalho oficial NT 2020.004
                col.Item().BorderBottom(1).BorderColor(Colors.Black).Padding(3).Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text("DANFE SIMPLIFICADO - ETIQUETA").Bold().FontSize(9.5f);
                        c.Item().Text($"NF-e Nº {nf.Numero:D9}  |  Série {nf.Serie:D3}").Bold().FontSize(8.5f);
                        c.Item().Text($"Emissão: {nf.DataEmissao.ToLocalTime():dd/MM/yyyy HH:mm}").FontSize(6.5f);
                    });
                    row.ConstantItem(20, Unit.Millimetre).Border(0.8f).BorderColor(Colors.Black)
                        .Padding(2).AlignCenter().AlignMiddle().Column(c =>
                        {
                            c.Item().AlignCenter().Text(nf.TipoOperacao == TipoOperacaoFiscal.Entrada ? "0 - ENTRADA" : "1 - SAÍDA").Bold().FontSize(6);
                        });
                });

                // Protocolo
                col.Item().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingVertical(2).PaddingHorizontal(3).Column(c =>
                {
                    var protoTexto = string.IsNullOrWhiteSpace(nf.ProtocoloAutorizacao)
                        ? $"Status: {nf.Status}"
                        : nf.DataAutorizacao.HasValue
                            ? $"{nf.ProtocoloAutorizacao} — {nf.DataAutorizacao.Value.ToLocalTime():dd/MM/yyyy HH:mm:ss}"
                            : nf.ProtocoloAutorizacao;
                    c.Item().Text(t =>
                    {
                        t.Span("Protocolo de Autorização: ").Bold().FontSize(6.5f);
                        t.Span(protoTexto).FontSize(6.5f);
                    });
                });

                // Código de barras Code 128 + Chave de Acesso
                col.Item().BorderBottom(1).BorderColor(Colors.Black).PaddingVertical(3).PaddingHorizontal(3).Column(c =>
                {
                    c.Item().AlignCenter().Text("CHAVE DE ACESSO").Bold().FontSize(5.5f);
                    if (!string.IsNullOrEmpty(barcodeSvg))
                    {
                        c.Item().PaddingVertical(2).Height(15, Unit.Millimetre).AlignCenter().Svg(barcodeSvg);
                    }
                    else
                    {
                        c.Item().PaddingVertical(4).AlignCenter().Text("(Chave de acesso indisponível)").Italic().FontSize(6);
                    }
                    c.Item().AlignCenter().Text(chaveFormatada).Bold().FontSize(6.2f);
                    c.Item().PaddingTop(1).AlignCenter().Text("Consulta de autenticidade: www.nfe.fazenda.gov.br/portal").FontSize(5);
                });

                // Emitente
                col.Item().BorderBottom(0.8f).BorderColor(Colors.Black).Padding(3).Column(c =>
                {
                    c.Item().Text("EMITENTE").Bold().FontSize(5.5f).FontColor(Colors.Grey.Darken2);
                    c.Item().Text(Truncar(emp.RazaoSocial, 60)).Bold().FontSize(7.5f);
                    c.Item().Text($"CNPJ: {emp.Cnpj}   |   IE: {emp.InscricaoEstadual ?? "ISENTO"}").FontSize(6.5f);
                    var cidadeEmit = $"{emp.Cidade ?? ""}/{emp.Uf ?? ""}".Trim('/');
                    if (!string.IsNullOrWhiteSpace(cidadeEmit))
                    {
                        c.Item().Text(cidadeEmit).FontSize(6.2f);
                    }
                });

                // Destinatário
                col.Item().BorderBottom(1).BorderColor(Colors.Black).Padding(3).Column(c =>
                {
                    c.Item().Text("DESTINATÁRIO").Bold().FontSize(5.5f).FontColor(Colors.Grey.Darken2);
                    c.Item().Text(Truncar(nf.DestinatarioRazaoSocial, 58)).Bold().FontSize(8.5f);
                    c.Item().Text($"CPF/CNPJ: {nf.DestinatarioCpfCnpj}").Bold().FontSize(7);

                    var linhaEnd = string.Join(", ", new[] { nf.DestinatarioLogradouro, nf.DestinatarioNumero }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    if (!string.IsNullOrWhiteSpace(nf.DestinatarioComplemento))
                        linhaEnd = $"{linhaEnd} - {nf.DestinatarioComplemento}";
                    if (!string.IsNullOrWhiteSpace(linhaEnd))
                        c.Item().Text(Truncar(linhaEnd, 65)).FontSize(6.8f);

                    var partesLoc = new List<string>();
                    if (!string.IsNullOrWhiteSpace(nf.DestinatarioBairro))
                        partesLoc.Add(nf.DestinatarioBairro);
                    var cidUf = $"{nf.DestinatarioMunicipio ?? ""}/{nf.DestinatarioUf}".Trim('/');
                    if (!string.IsNullOrWhiteSpace(cidUf))
                        partesLoc.Add(cidUf);
                    if (partesLoc.Count > 0)
                        c.Item().Text(Truncar(string.Join(" — ", partesLoc), 65)).FontSize(6.8f);

                    if (!string.IsNullOrWhiteSpace(nf.DestinatarioCep))
                        c.Item().Text($"CEP: {nf.DestinatarioCep}").Bold().FontSize(7.5f);
                });

                // Referência do pedido e total
                col.Item().BorderBottom(0.8f).BorderColor(Colors.Black).Background(Colors.Grey.Lighten4).Padding(3).Row(row =>
                {
                    row.RelativeItem(2).Column(c =>
                    {
                        if (imp != null)
                        {
                            c.Item().Text(t =>
                            {
                                t.Span("Pedido Canal: ").Bold().FontSize(6.5f);
                                t.Span($"{imp.Channel} #{imp.ExternalOrderId}").Bold().FontSize(7);
                            });
                        }
                        if (nf.PedidoVenda != null && !string.IsNullOrWhiteSpace(nf.PedidoVenda.Numero))
                        {
                            c.Item().Text(t =>
                            {
                                t.Span("Pedido ERP: ").Bold().FontSize(6.5f);
                                t.Span(nf.PedidoVenda.Numero).FontSize(6.5f);
                            });
                        }
                        if (imp != null && !string.IsNullOrWhiteSpace(imp.Transportadora))
                        {
                            c.Item().Text($"Transp.: {Truncar(imp.Transportadora, 28)}").FontSize(6);
                        }
                    });
                    row.RelativeItem(1).AlignRight().AlignMiddle().Column(c =>
                    {
                        c.Item().AlignRight().Text("VALOR TOTAL").FontSize(5.5f).FontColor(Colors.Grey.Darken2);
                        c.Item().AlignRight().Text(nf.ValorTotalNota.ToString("C2", culture)).Bold().FontSize(9.5f);
                    });
                });

                // Resumo compacto dos itens (limitado a caber em 1 etiqueta 100x150 mm)
                var itensOrdenados = nf.Itens.OrderBy(i => i.NumeroItem).ToList();
                var totalUnidades = itensOrdenados.Sum(i => i.Quantidade);
                var exibidos = itensOrdenados.Take(MaxItensPorEtiqueta).ToList();
                var restantes = itensOrdenados.Count - exibidos.Count;

                col.Item().Padding(3).Column(c =>
                {
                    c.Item().Text($"RESUMO DOS ITENS ({itensOrdenados.Count} item(ns) / {totalUnidades.ToString("0.###", culture)} un.)")
                        .Bold().FontSize(5.8f).FontColor(Colors.Grey.Darken2);

                    c.Item().PaddingTop(1).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(9, Unit.Millimetre);
                            cols.ConstantColumn(16, Unit.Millimetre);
                            cols.RelativeColumn();
                        });

                        table.Header(h =>
                        {
                            h.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Text("QTD").Bold().FontSize(5.5f);
                            h.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Text("SKU").Bold().FontSize(5.5f);
                            h.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Medium).Text("DESCRIÇÃO").Bold().FontSize(5.5f);
                        });

                        foreach (var it in exibidos)
                        {
                            table.Cell().PaddingTop(1).Text(it.Quantidade.ToString("0.##", culture)).Bold().FontSize(6);
                            table.Cell().PaddingTop(1).Text(Truncar(it.CodigoProduto, 12)).FontSize(5.6f);
                            table.Cell().PaddingTop(1).Text(Truncar(it.DescricaoProduto, 38)).FontSize(5.8f);
                        }
                    });

                    if (restantes > 0)
                    {
                        c.Item().PaddingTop(2).Text($"... e mais {restantes} item(ns) (Total: {totalUnidades.ToString("0.###", culture)} un.)")
                            .Italic().Bold().FontSize(6);
                    }
                });
            });
        });
    }

    private static string FormatarChaveAcesso(string chave)
    {
        if (string.IsNullOrWhiteSpace(chave) || chave.Length < 44) return chave ?? "";
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < chave.Length; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append(' ');
            sb.Append(chave[i]);
        }
        return sb.ToString();
    }

    private static string Truncar(string? texto, int max)
    {
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var t = texto.Trim();
        return t.Length <= max ? t : t[..(max - 1)] + "…";
    }
}
