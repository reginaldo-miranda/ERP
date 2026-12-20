using ERP.Application.Common.Exceptions;
using ERP.Application.Common.Interfaces;
using ERP.Application.Common.Models;
using ERP.Application.Empresas.DTOs;
using ERP.Application.Fiscal.Common;
using ERP.Domain.Core.Entities;
using ERP.Domain.Core.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Application.Empresas.Commands.AtualizarEmpresa;

public record AtualizarEmpresaCommand(
    int Id,
    string RazaoSocial,
    string Cnpj,
    string? NomeFantasia,
    string? InscricaoEstadual,
    string? InscricaoMunicipal,
    string? Email,
    string? Telefone,
    string? Logradouro,
    string? Numero,
    string? Complemento,
    string? Bairro,
    string? Cidade,
    string? Uf,
    string? Cep,
    string? RegimeTributario,
    string? MetodoCusteio,
    int? CodigoIbgeMunicipio = null,
    string? AdminNome = null,
    string? AdminEmail = null,
    string? AdminSenha = null,
    bool VincularAdminExistente = false) : IRequest<Result<EmpresaDto>>;

public class AtualizarEmpresaCommandValidator : AbstractValidator<AtualizarEmpresaCommand>
{
    public AtualizarEmpresaCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0);
        RuleFor(x => x.RazaoSocial).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Cnpj).NotEmpty().Length(14);
    }
}

public class AtualizarEmpresaCommandHandler : IRequestHandler<AtualizarEmpresaCommand, Result<EmpresaDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IApiNfeSyncService _apiNfeSync;
    private readonly IIdentityService _identityService;

    public AtualizarEmpresaCommandHandler(
        IApplicationDbContext context,
        IApiNfeSyncService apiNfeSync,
        IIdentityService identityService)
    {
        _context = context;
        _apiNfeSync = apiNfeSync;
        _identityService = identityService;
    }

    public async Task<Result<EmpresaDto>> Handle(AtualizarEmpresaCommand request, CancellationToken cancellationToken)
    {
        var empresa = await _context.Empresas.FindAsync(new object[] { request.Id }, cancellationToken);

        if (empresa == null)
            throw new NotFoundException(nameof(Domain.Core.Entities.Empresa), request.Id);

        if (!string.IsNullOrWhiteSpace(request.AdminEmail))
        {
            var adminEmail = request.AdminEmail.Trim();
            bool existe = await _identityService.UsuarioExisteAsync(adminEmail);

            if (existe)
            {
                var todos = await _identityService.ObterTodosUsuariosAsync();
                var uid = todos.FirstOrDefault(u => string.Equals(u.Email, adminEmail, StringComparison.OrdinalIgnoreCase)).Id;
                if (string.IsNullOrWhiteSpace(uid))
                    return Result<EmpresaDto>.Falha("Não foi possível localizar o usuário informado.");

                await _identityService.AdicionarAoPapelAsync(uid, "Administrador");

                bool jaVinculado = await _context.UsuarioEmpresas
                    .AnyAsync(ue => ue.UsuarioId == uid && ue.EmpresaId == empresa.Id, cancellationToken);
                if (!jaVinculado)
                {
                    _context.UsuarioEmpresas.Add(new UsuarioEmpresa
                    {
                        UsuarioId = uid,
                        EmpresaId = empresa.Id
                    });
                }

                if (!string.IsNullOrWhiteSpace(request.AdminSenha))
                {
                    if (request.AdminSenha.Length < 6)
                        return Result<EmpresaDto>.Falha("A nova senha deve ter no mínimo 6 caracteres.");

                    bool resetOk = await _identityService.ResetarSenhaAsync(uid, request.AdminSenha);
                    if (!resetOk)
                        return Result<EmpresaDto>.Falha("Erro ao redefinir a senha do administrador (verifique se contém maiúscula, minúscula, número e símbolo).");
                }
            }
            else
            {
                if (request.VincularAdminExistente)
                    return Result<EmpresaDto>.Falha("Nenhum usuário encontrado com este e-mail para vincular.");

                if (string.IsNullOrWhiteSpace(request.AdminNome))
                    return Result<EmpresaDto>.Falha("Informe o nome completo do administrador.");

                if (string.IsNullOrWhiteSpace(request.AdminSenha) || request.AdminSenha.Length < 6)
                    return Result<EmpresaDto>.Falha("Informe uma senha de pelo menos 6 caracteres para o administrador.");

                var (sucesso, novoUid, erros) = await _identityService.CriarUsuarioAsync(
                    adminEmail,
                    request.AdminSenha,
                    request.AdminNome.Trim());

                if (!sucesso || string.IsNullOrWhiteSpace(novoUid))
                    return Result<EmpresaDto>.Falha(erros.Length > 0 ? erros : new[] { "Erro ao criar usuário administrador." });

                await _identityService.AdicionarAoPapelAsync(novoUid, "Administrador");
                _context.UsuarioEmpresas.Add(new UsuarioEmpresa
                {
                    UsuarioId = novoUid,
                    EmpresaId = empresa.Id
                });
            }
        }

        empresa.RazaoSocial = request.RazaoSocial;
        empresa.Cnpj = request.Cnpj;
        empresa.NomeFantasia = request.NomeFantasia;
        empresa.InscricaoEstadual = request.InscricaoEstadual;
        empresa.InscricaoMunicipal = request.InscricaoMunicipal;
        empresa.Email = request.Email;
        empresa.Telefone = request.Telefone;
        empresa.Logradouro = request.Logradouro;
        empresa.Numero = request.Numero;
        empresa.Complemento = request.Complemento;
        empresa.Bairro = request.Bairro;
        empresa.Cidade = request.Cidade;
        empresa.Uf = request.Uf;
        empresa.Cep = request.Cep;
        if (request.CodigoIbgeMunicipio.HasValue)
            empresa.CodigoIbgeMunicipio = request.CodigoIbgeMunicipio;
        empresa.RegimeTributario = request.RegimeTributario;
        empresa.MetodoCusteio = request.MetodoCusteio;

        await _context.SaveChangesAsync(cancellationToken);
        await _apiNfeSync.SincronizarEmpresaAsync(empresa.Id, cancellationToken);

        return Result<EmpresaDto>.Ok(new EmpresaDto
        {
            Id = empresa.Id,
            RazaoSocial = empresa.RazaoSocial,
            NomeFantasia = empresa.NomeFantasia,
            Cnpj = empresa.Cnpj,
            Email = empresa.Email,
            Ativo = empresa.Ativo,
            CriadoEm = empresa.CriadoEm
        });
    }
}
