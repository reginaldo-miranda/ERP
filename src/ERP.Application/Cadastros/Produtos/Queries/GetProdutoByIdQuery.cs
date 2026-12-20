using ERP.Application.Cadastros.Produtos.DTOs;
using ERP.Application.Common.Interfaces;
using ERP.Application.Common.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Application.Cadastros.Produtos.Queries;

public record GetProdutoByIdQuery(int Id) : IRequest<Result<ProdutoDto>>;

public class GetProdutoByIdQueryHandler : IRequestHandler<GetProdutoByIdQuery, Result<ProdutoDto>>
{
    private readonly IApplicationDbContext _context;

    public GetProdutoByIdQueryHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Result<ProdutoDto>> Handle(GetProdutoByIdQuery request, CancellationToken cancellationToken)
    {
        var p = await _context.Produtos
            .Include(x => x.Categoria)
            .Include(x => x.UnidadeMedida)
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);

        if (p == null)
            return Result<ProdutoDto>.Falha("Produto não encontrado.");

        var fornecedores = await _context.ProdutosFornecedores
            .AsNoTracking()
            .Include(pf => pf.Fornecedor)
            .Where(pf => pf.ProdutoId == p.Id)
            .OrderBy(pf => pf.Fornecedor.RazaoSocial)
            .Select(pf => new ProdutoFornecedorVinculoDto
            {
                Id = pf.Id,
                FornecedorId = pf.FornecedorId,
                FornecedorNome = pf.Fornecedor.RazaoSocial,
                FornecedorCnpj = pf.Fornecedor.Cnpj,
                CodigoProdutoFornecedor = pf.CodigoProdutoFornecedor,
                DescricaoProdutoFornecedor = pf.DescricaoProdutoFornecedor,
                UnidadeMedidaFornecedor = pf.UnidadeMedidaFornecedor,
                FatorConversao = pf.FatorConversao
            })
            .ToListAsync(cancellationToken);

        return Result<ProdutoDto>.Ok(new ProdutoDto
        {
            Id = p.Id,
            Codigo = p.Codigo,
            Nome = p.Nome,
            Descricao = p.Descricao,
            CategoriaId = p.CategoriaId,
            CategoriaNome = p.Categoria?.Nome,
            UnidadeMedidaId = p.UnidadeMedidaId,
            UnidadeMedidaSigla = p.UnidadeMedida?.Sigla,
            PrecoVenda = p.PrecoVenda,
            PrecoCusto = p.PrecoCusto,
            EstoqueMinimo = p.EstoqueMinimo,
            ControlaLote = p.ControlaLote,
            ControlaSerie = p.ControlaSerie,
            Ncm = p.Ncm,
            Cest = p.Cest,
            Cfop = p.Cfop,
            CodigoBarras = p.CodigoBarras,
            ImagemUrl = p.ImagemUrl,
            Marca = p.Marca,
            PesoGramas = p.PesoGramas,
            AlturaCm = p.AlturaCm,
            LarguraCm = p.LarguraCm,
            ComprimentoCm = p.ComprimentoCm,
            LocalizacaoEstoque = p.LocalizacaoEstoque,
            Ativo = p.Ativo,
            Fornecedores = fornecedores
        });
    }
}
