namespace ERP.Application.Common.Interfaces;

/// <summary>
/// Serviço para consulta de NCM por descrição (BrasilAPI + catálogo local)
/// e consulta de dados de produto por código de barras EAN/GTIN.
/// </summary>
public interface IProdutoLookupService
{
    Task<List<NcmBuscaDto>> BuscarNcmPorNomeAsync(string termo, CancellationToken cancellationToken = default);
    Task<ProdutoEanLookupDto?> BuscarProdutoPorEanAsync(string ean, CancellationToken cancellationToken = default);
}

public class NcmBuscaDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Descricao { get; set; } = string.Empty;
    public string Fonte { get; set; } = string.Empty;
}

public class ProdutoEanLookupDto
{
    public string Ean { get; set; } = string.Empty;
    public string Nome { get; set; } = string.Empty;
    public string? Marca { get; set; }
    public string? Descricao { get; set; }
    public string? Ncm { get; set; }
    public string? Cest { get; set; }
    public string? ImagemUrl { get; set; }
    public string Fonte { get; set; } = string.Empty;
}
