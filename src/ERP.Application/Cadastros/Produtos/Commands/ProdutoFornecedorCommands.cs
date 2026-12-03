using ERP.Application.Cadastros.Produtos.DTOs;
using ERP.Application.Common.Interfaces;
using ERP.Application.Common.Models;
using ERP.Domain.Core.Entities.Compras;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Application.Cadastros.Produtos.Commands;

public record VincularProdutoFornecedorCommand(
    int ProdutoId,
    int FornecedorId,
    string CodigoProdutoFornecedor,
    string? DescricaoProdutoFornecedor = null,
    string? UnidadeMedidaFornecedor = null,
    decimal FatorConversao = 1.0m) : IRequest<Result<ProdutoFornecedorVinculoDto>>;

public record RemoverProdutoFornecedorCommand(int Id) : IRequest<Result>;

public class ProdutoFornecedorCommandsHandler :
    IRequestHandler<VincularProdutoFornecedorCommand, Result<ProdutoFornecedorVinculoDto>>,
    IRequestHandler<RemoverProdutoFornecedorCommand, Result>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _empresaService;

    public ProdutoFornecedorCommandsHandler(IApplicationDbContext context, ICurrentEmpresaService empresaService)
    {
        _context = context;
        _empresaService = empresaService;
    }

    public async Task<Result<ProdutoFornecedorVinculoDto>> Handle(VincularProdutoFornecedorCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.CodigoProdutoFornecedor))
            return Result<ProdutoFornecedorVinculoDto>.Falha("Informe o código do produto no fornecedor.");

        var codigo = request.CodigoProdutoFornecedor.Trim();

        var produto = await _context.Produtos.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.ProdutoId, cancellationToken);
        if (produto == null)
            return Result<ProdutoFornecedorVinculoDto>.Falha("Produto não encontrado.");

        var fornecedor = await _context.Fornecedores.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == request.FornecedorId, cancellationToken);
        if (fornecedor == null)
            return Result<ProdutoFornecedorVinculoDto>.Falha("Fornecedor não encontrado.");

        int empresaId = _empresaService.EmpresaId ?? produto.EmpresaId;

        var duplicado = await _context.ProdutosFornecedores.AnyAsync(
            pf => pf.FornecedorId == request.FornecedorId && pf.CodigoProdutoFornecedor == codigo,
            cancellationToken);

        if (duplicado)
            return Result<ProdutoFornecedorVinculoDto>.Falha($"O código '{codigo}' já está vinculado para o fornecedor '{fornecedor.RazaoSocial}'.");

        var vinculo = new ProdutoFornecedor
        {
            EmpresaId = empresaId,
            ProdutoId = request.ProdutoId,
            FornecedorId = request.FornecedorId,
            CodigoProdutoFornecedor = codigo,
            DescricaoProdutoFornecedor = string.IsNullOrWhiteSpace(request.DescricaoProdutoFornecedor) ? null : request.DescricaoProdutoFornecedor.Trim(),
            UnidadeMedidaFornecedor = string.IsNullOrWhiteSpace(request.UnidadeMedidaFornecedor) ? null : request.UnidadeMedidaFornecedor.Trim(),
            FatorConversao = request.FatorConversao > 0 ? request.FatorConversao : 1.0m
        };

        _context.ProdutosFornecedores.Add(vinculo);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<ProdutoFornecedorVinculoDto>.Ok(new ProdutoFornecedorVinculoDto
        {
            Id = vinculo.Id,
            FornecedorId = fornecedor.Id,
            FornecedorNome = fornecedor.RazaoSocial,
            FornecedorCnpj = fornecedor.Cnpj,
            CodigoProdutoFornecedor = vinculo.CodigoProdutoFornecedor,
            DescricaoProdutoFornecedor = vinculo.DescricaoProdutoFornecedor,
            UnidadeMedidaFornecedor = vinculo.UnidadeMedidaFornecedor,
            FatorConversao = vinculo.FatorConversao
        });
    }

    public async Task<Result> Handle(RemoverProdutoFornecedorCommand request, CancellationToken cancellationToken)
    {
        var vinculo = await _context.ProdutosFornecedores.FindAsync(new object[] { request.Id }, cancellationToken);
        if (vinculo == null)
            return Result.Falha("Vínculo não encontrado.");

        _context.ProdutosFornecedores.Remove(vinculo);
        await _context.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }
}
