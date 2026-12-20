using ERP.Application.Common.Interfaces;
using ERP.Application.Common.Models;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Application.Cadastros.Produtos.Commands;

public record UpdateProdutoCommand(int Id, string? Codigo, string Nome, string? Descricao, int? CategoriaId, int? UnidadeMedidaId, decimal PrecoVenda, decimal PrecoCusto, decimal EstoqueMinimo, bool ControlaLote, bool ControlaSerie, string? Ncm, string? Cest, string? Cfop, string? CodigoBarras, bool Ativo, string? ImagemUrl = null, string? Marca = null, int? PesoGramas = null, int? AlturaCm = null, int? LarguraCm = null, int? ComprimentoCm = null, string? LocalizacaoEstoque = null) : IRequest<Result>;

public class UpdateProdutoCommandValidator : AbstractValidator<UpdateProdutoCommand>
{
    public UpdateProdutoCommandValidator()
    {
        RuleFor(x => x.Codigo).MaximumLength(50).When(x => !string.IsNullOrWhiteSpace(x.Codigo));
        RuleFor(x => x.Nome).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Marca).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.Marca));
        RuleFor(x => x.PesoGramas).GreaterThanOrEqualTo(0).When(x => x.PesoGramas.HasValue);
        RuleFor(x => x.AlturaCm).GreaterThanOrEqualTo(0).When(x => x.AlturaCm.HasValue);
        RuleFor(x => x.LarguraCm).GreaterThanOrEqualTo(0).When(x => x.LarguraCm.HasValue);
        RuleFor(x => x.ComprimentoCm).GreaterThanOrEqualTo(0).When(x => x.ComprimentoCm.HasValue);
        RuleFor(x => x.LocalizacaoEstoque).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.LocalizacaoEstoque));
    }
}

public class UpdateProdutoCommandHandler : IRequestHandler<UpdateProdutoCommand, Result>
{
    private readonly IApplicationDbContext _context;
    public UpdateProdutoCommandHandler(IApplicationDbContext context) => _context = context;

    public async Task<Result> Handle(UpdateProdutoCommand request, CancellationToken cancellationToken)
    {
        var p = await _context.Produtos.FindAsync(new object[] { request.Id }, cancellationToken);
        if (p == null) return Result.Falha("Produto não encontrado.");

        var codigoAuxiliar = string.IsNullOrWhiteSpace(request.Codigo) ? null : request.Codigo.Trim();
        if (codigoAuxiliar != null && await _context.Produtos.AnyAsync(x => x.Id != request.Id && x.Codigo == codigoAuxiliar, cancellationToken))
            return Result.Falha($"Já existe outro produto com o código auxiliar '{codigoAuxiliar}'.");

        p.Codigo = codigoAuxiliar; p.Nome = request.Nome; p.Descricao = request.Descricao;
        p.CategoriaId = request.CategoriaId; p.UnidadeMedidaId = request.UnidadeMedidaId;
        p.PrecoVenda = request.PrecoVenda; p.PrecoCusto = request.PrecoCusto; p.EstoqueMinimo = request.EstoqueMinimo;
        p.ControlaLote = request.ControlaLote; p.ControlaSerie = request.ControlaSerie;
        p.Ncm = request.Ncm; p.Cest = request.Cest; p.Cfop = request.Cfop; p.CodigoBarras = request.CodigoBarras;
        p.ImagemUrl = request.ImagemUrl;
        p.Marca = string.IsNullOrWhiteSpace(request.Marca) ? null : request.Marca.Trim();
        p.PesoGramas = request.PesoGramas;
        p.AlturaCm = request.AlturaCm;
        p.LarguraCm = request.LarguraCm;
        p.ComprimentoCm = request.ComprimentoCm;
        p.LocalizacaoEstoque = string.IsNullOrWhiteSpace(request.LocalizacaoEstoque) ? null : request.LocalizacaoEstoque.Trim();
        p.Ativo = request.Ativo;
        await _context.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }
}
