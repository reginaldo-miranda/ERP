using System.Globalization;
using ERP.Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Unit = QuestPDF.Infrastructure.Unit;

namespace ERP.Application.Marketplaces.Queries;

/// <summary>
/// Gera Romaneio de Coleta / Despacho em PDF A4 Paisagem com protocolo de assinatura do motorista/coletor.
/// </summary>
public record GerarRomaneioDespachoPdfQuery(IReadOnlyList<int> PedidoVendaIds) : IRequest<byte[]>;

public class GerarRomaneioDespachoPdfQueryHandler : IRequestHandler<GerarRomaneioDespachoPdfQuery, byte[]>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _currentEmpresaService;

    public GerarRomaneioDespachoPdfQueryHandler(
        IApplicationDbContext context,
        ICurrentEmpresaService currentEmpresaService)
    {
        _context = context;
        _currentEmpresaService = currentEmpresaService;
    }

    public async Task<byte[]> Handle(GerarRomaneioDespachoPdfQuery request, CancellationToken cancellationToken)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        int empresaId = _currentEmpresaService.EmpresaId
            ?? throw new InvalidOperationException("Empresa ativa não identificada.");

        var ids = request.PedidoVendaIds
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (ids.Count == 0)
            throw new InvalidOperationException("Selecione ao menos um pedido importado para gerar o Romaneio de Despacho.");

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
            .OrderBy(i => i.Transportadora ?? "ZZZ")
            .ThenBy(i => i.ImportadoEm)
            .ToListAsync(cancellationToken);

        if (registros.Count == 0)
            throw new KeyNotFoundException("Nenhum pedido marketplace importado encontrado para os IDs selecionados.");

        var culture = new CultureInfo("pt-BR");
        var emitidoEm = DateTime.Now;

        var linhas = registros.Select((reg, idx) =>
        {
            var pedido = reg.PedidoVenda!;
            var endereco = pedido.Cliente?.Enderecos?.FirstOrDefault(e => e.Principal)
                           ?? pedido.Cliente?.Enderecos?.FirstOrDefault();

            var municipio = !string.IsNullOrWhiteSpace(reg.NotaFiscal?.DestinatarioMunicipio)
                ? reg.NotaFiscal.DestinatarioMunicipio
                : endereco?.Cidade ?? "";
            var uf = !string.IsNullOrWhiteSpace(reg.NotaFiscal?.DestinatarioUf)
                ? reg.NotaFiscal.DestinatarioUf
                : endereco?.Uf ?? "";
            var cep = !string.IsNullOrWhiteSpace(reg.NotaFiscal?.DestinatarioCep)
                ? reg.NotaFiscal.DestinatarioCep
                : endereco?.Cep ?? "";

            var localidade = string.IsNullOrWhiteSpace(municipio) && string.IsNullOrWhiteSpace(uf)
                ? "-"
                : $"{municipio}/{uf}" + (string.IsNullOrWhiteSpace(cep) ? "" : $" - {cep}");

            var pesoGramas = pedido.Itens.Sum(it => (it.Produto?.PesoGramas ?? 0) * it.Quantidade);
            var pesoKg = Math.Round(pesoGramas / 1000m, 3);

            var nfeStr = reg.NotaFiscal != null
                ? $"{reg.NotaFiscal.Numero}/{reg.NotaFiscal.Serie}"
                : "-";

            return new
            {
                Ordem = idx + 1,
                PedidoCanal = $"{reg.Channel} #{reg.ExternalOrderId}",
                PedidoErp = pedido.Numero,
                Nfe = nfeStr,
                Destinatario = pedido.Cliente?.Nome ?? reg.NotaFiscal?.DestinatarioRazaoSocial ?? "-",
                Localidade = localidade,
                Transportadora = string.IsNullOrWhiteSpace(reg.Transportadora) ? "Não informada" : reg.Transportadora.Trim(),
                Rastreio = string.IsNullOrWhiteSpace(reg.CodigoRastreio) ? "-" : reg.CodigoRastreio.Trim(),
                PesoKg = pesoKg
            };
        }).ToList();

        var pesoTotalKg = linhas.Sum(l => l.PesoKg);
        var resumoTransp = linhas
            .GroupBy(l => l.Transportadora)
            .Select(g => $"{g.Key}: {g.Count()} vol.")
            .ToList();

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(10, Unit.Millimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(7.5f).FontFamily("Arial").FontColor(Colors.Black));

                page.Header().Column(h =>
                {
                    h.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("ROMANEIO DE COLETA / DESPACHO").Bold().FontSize(13);
                            c.Item().Text($"{empresa.RazaoSocial}  |  CNPJ: {empresa.Cnpj}").FontSize(8).FontColor(Colors.Grey.Darken2);
                        });
                        row.ConstantItem(95, Unit.Millimetre).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text($"Emitido em: {emitidoEm:dd/MM/yyyy HH:mm}").FontSize(7.5f);
                            c.Item().AlignRight().Text($"Pedidos / Volumes: {linhas.Count}   |   Peso Est.: {pesoTotalKg.ToString("N3", culture)} kg")
                                .Bold().FontSize(8);
                        });
                    });
                    if (resumoTransp.Count > 0)
                    {
                        h.Item().PaddingTop(2).Text($"Resumo por transportadora: {string.Join("  •  ", resumoTransp)}")
                            .FontSize(7).FontColor(Colors.Grey.Darken2);
                    }
                    h.Item().PaddingTop(3).LineHorizontal(1).LineColor(Colors.Grey.Darken1);
                });

                page.Content().PaddingTop(5).Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(8, Unit.Millimetre);   // #
                            cols.ConstantColumn(30, Unit.Millimetre);  // Pedido Canal
                            cols.ConstantColumn(22, Unit.Millimetre);  // Pedido ERP
                            cols.ConstantColumn(19, Unit.Millimetre);  // NF-e
                            cols.RelativeColumn(2.2f);                 // Destinatário
                            cols.RelativeColumn(2.0f);                 // Cidade/UF - CEP
                            cols.ConstantColumn(28, Unit.Millimetre);  // Transportadora
                            cols.ConstantColumn(32, Unit.Millimetre);  // Rastreio
                            cols.ConstantColumn(16, Unit.Millimetre);  // Peso
                            cols.ConstantColumn(9, Unit.Millimetre);   // Check
                        });

                        table.Header(th =>
                        {
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).AlignCenter().Text("#").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("PEDIDO CANAL").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("PEDIDO ERP").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("NF-E").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("DESTINATÁRIO").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("CIDADE/UF - CEP").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("TRANSPORTADORA").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).Text("RASTREIO").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).AlignRight().Text("PESO (kg)").Bold().FontSize(6.8f);
                            th.Cell().Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Black).Padding(2).AlignCenter().Text("[ ]").Bold().FontSize(6.8f);
                        });

                        foreach (var l in linhas)
                        {
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).AlignCenter().Text(l.Ordem.ToString()).FontSize(7);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.PedidoCanal).Bold().FontSize(7);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.PedidoErp).FontSize(7);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.Nfe).FontSize(7);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.Destinatario).FontSize(7);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.Localidade).FontSize(6.8f);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.Transportadora).FontSize(6.8f);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).Text(l.Rastreio).FontSize(6.8f);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).AlignRight()
                                .Text(l.PesoKg > 0 ? l.PesoKg.ToString("N3", culture) : "-").FontSize(7);
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten1).Padding(2.5f).AlignCenter().AlignMiddle()
                                .Element(e => e.Width(9).Height(9).Border(0.7f).BorderColor(Colors.Black));
                        }
                    });

                    // Protocolo de Coleta / Assinatura
                    col.Item().PaddingTop(10).ShowEntire().Border(1).BorderColor(Colors.Grey.Darken1).Padding(8).Column(proto =>
                    {
                        proto.Item().Text("PROTOCOLO DE RECEBIMENTO E COLETA").Bold().FontSize(8.5f);
                        proto.Item().PaddingTop(2).Text("Declaro que recebi os volumes acima relacionados, conferidos em quantidade e integridade externa, para transporte/entrega aos destinatários.")
                            .FontSize(7).FontColor(Colors.Grey.Darken2);

                        proto.Item().PaddingTop(8).Row(r =>
                        {
                            r.RelativeItem(2).Column(c =>
                            {
                                c.Item().Text("Transportadora / Empresa Coletora:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                            r.ConstantItem(8, Unit.Millimetre);
                            r.RelativeItem(2).Column(c =>
                            {
                                c.Item().Text("Nome do Motorista / Coletor:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                            r.ConstantItem(8, Unit.Millimetre);
                            r.RelativeItem(1).Column(c =>
                            {
                                c.Item().Text("CPF / RG:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                        });

                        proto.Item().PaddingTop(8).Row(r =>
                        {
                            r.RelativeItem(1).Column(c =>
                            {
                                c.Item().Text("Placa do Veículo:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                            r.ConstantItem(8, Unit.Millimetre);
                            r.RelativeItem(1.2f).Column(c =>
                            {
                                c.Item().Text("Data e Hora da Coleta:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                            r.ConstantItem(8, Unit.Millimetre);
                            r.RelativeItem(1).Column(c =>
                            {
                                c.Item().Text("Qtd. Volumes Conferidos:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                            r.ConstantItem(8, Unit.Millimetre);
                            r.RelativeItem(2).Column(c =>
                            {
                                c.Item().Text("Assinatura do Responsável pela Coleta:").FontSize(6.5f).Bold();
                                c.Item().PaddingTop(10).LineHorizontal(0.6f).LineColor(Colors.Black);
                            });
                        });
                    });
                });

                page.Footer().Row(r =>
                {
                    r.RelativeItem().Text($"ERP MultiEmpresa — Romaneio emitido em {emitidoEm:dd/MM/yyyy HH:mm}").FontSize(6.5f).FontColor(Colors.Grey.Darken1);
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
}
