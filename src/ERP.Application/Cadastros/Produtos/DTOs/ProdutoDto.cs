namespace ERP.Application.Cadastros.Produtos.DTOs;

public class ProdutoDto
{
    public int Id { get; set; }
    public string? Codigo { get; set; }
    public string Nome { get; set; } = string.Empty;
    public string? Descricao { get; set; }
    public int? CategoriaId { get; set; }
    public string? CategoriaNome { get; set; }
    public int? UnidadeMedidaId { get; set; }
    public string? UnidadeMedidaSigla { get; set; }
    public decimal PrecoVenda { get; set; }
    public decimal PrecoCusto { get; set; }
    public decimal EstoqueMinimo { get; set; }
    public bool ControlaLote { get; set; }
    public bool ControlaSerie { get; set; }
    public string? Ncm { get; set; }
    public string? Cest { get; set; }
    public string? Cfop { get; set; }
    public string? CodigoBarras { get; set; }
    public string? ImagemUrl { get; set; }
    public string? Marca { get; set; }
    public int? PesoGramas { get; set; }
    public int? AlturaCm { get; set; }
    public int? LarguraCm { get; set; }
    public int? ComprimentoCm { get; set; }
    public string? LocalizacaoEstoque { get; set; }
    public bool Ativo { get; set; }
    public List<ProdutoFornecedorVinculoDto> Fornecedores { get; set; } = new();
}

public class ProdutoFornecedorVinculoDto
{
    public int Id { get; set; }
    public int FornecedorId { get; set; }
    public string FornecedorNome { get; set; } = string.Empty;
    public string? FornecedorCnpj { get; set; }
    public string CodigoProdutoFornecedor { get; set; } = string.Empty;
    public string? DescricaoProdutoFornecedor { get; set; }
    public string? UnidadeMedidaFornecedor { get; set; }
    public decimal FatorConversao { get; set; } = 1.0m;
}

public class ProdutoListItemDto
{
    public int Id { get; set; }
    public string? Codigo { get; set; }
    public string Nome { get; set; } = string.Empty;
    public string? CategoriaNome { get; set; }
    public string? UnidadeSigla { get; set; }
    public decimal PrecoVenda { get; set; }
    public string? ImagemUrl { get; set; }
    public bool Ativo { get; set; }
}
