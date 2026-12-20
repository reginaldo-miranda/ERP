using MediatR;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace ERP.Application.Fiscal.Queries;

/// <summary>
/// Gera um único PDF contendo as DANFEs A4 de múltiplas notas fiscais unificadas.
/// </summary>
public record GerarDanfeA4LotePdfQuery(IReadOnlyList<int> NotaFiscalIds) : IRequest<byte[]>;

public class GerarDanfeA4LotePdfQueryHandler : IRequestHandler<GerarDanfeA4LotePdfQuery, byte[]>
{
    private readonly IMediator _mediator;

    public GerarDanfeA4LotePdfQueryHandler(IMediator mediator)
    {
        _mediator = mediator;
    }

    public async Task<byte[]> Handle(GerarDanfeA4LotePdfQuery request, CancellationToken cancellationToken)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var ids = request.NotaFiscalIds
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (ids.Count == 0)
            throw new InvalidOperationException("Nenhuma Nota Fiscal informada para impressão.");

        var pdfs = new List<byte[]>(ids.Count);
        foreach (var id in ids)
        {
            var pdf = await _mediator.Send(new GerarDanfePdfQuery(id), cancellationToken);
            if (pdf is { Length: > 0 })
                pdfs.Add(pdf);
        }

        if (pdfs.Count == 0)
            throw new InvalidOperationException("Não foi possível gerar o PDF de nenhuma das notas selecionadas.");

        if (pdfs.Count == 1)
            return pdfs[0];

        var tempFiles = new List<string>(pdfs.Count + 1);
        try
        {
            foreach (var bytes in pdfs)
            {
                var tempPath = Path.Combine(Path.GetTempPath(), $"danfe_lote_{Guid.NewGuid():N}.pdf");
                await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
                tempFiles.Add(tempPath);
            }

            var outputPath = Path.Combine(Path.GetTempPath(), $"danfe_lote_merged_{Guid.NewGuid():N}.pdf");
            tempFiles.Add(outputPath);

            var op = DocumentOperation.LoadFile(tempFiles[0]);
            for (int i = 1; i < tempFiles.Count - 1; i++)
            {
                op = op.MergeFile(tempFiles[i]);
            }
            op.Save(outputPath);

            return await File.ReadAllBytesAsync(outputPath, cancellationToken);
        }
        finally
        {
            foreach (var f in tempFiles)
            {
                try
                {
                    if (File.Exists(f)) File.Delete(f);
                }
                catch
                {
                    // Ignora falha de limpeza de arquivo temporário.
                }
            }
        }
    }
}
