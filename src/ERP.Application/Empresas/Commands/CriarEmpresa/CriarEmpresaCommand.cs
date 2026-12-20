using ERP.Application.Common.Interfaces;
using ERP.Application.Common.Models;
using ERP.Application.Empresas.DTOs;
using ERP.Application.Fiscal.Common;
using ERP.Domain.Core.Entities;
using ERP.Domain.Core.Interfaces;
using FluentValidation;
using MediatR;

namespace ERP.Application.Empresas.Commands.CriarEmpresa;

public record CriarEmpresaCommand(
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

public class CriarEmpresaCommandValidator : AbstractValidator<CriarEmpresaCommand>
{
    public CriarEmpresaCommandValidator()
    {
        RuleFor(x => x.RazaoSocial)
            .NotEmpty().WithMessage("A razão social é obrigatória.")
            .MaximumLength(300).WithMessage("A razão social deve ter no máximo 300 caracteres.");

        RuleFor(x => x.Cnpj)
            .NotEmpty().WithMessage("O CNPJ é obrigatório.")
            .Length(14).WithMessage("O CNPJ deve ter 14 dígitos (sem formatação).");
    }
}

public class CriarEmpresaCommandHandler : IRequestHandler<CriarEmpresaCommand, Result<EmpresaDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IApiNfeSyncService _apiNfeSync;
    private readonly IIdentityService _identityService;

    public CriarEmpresaCommandHandler(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        IApiNfeSyncService apiNfeSync,
        IIdentityService identityService)
    {
        _context = context;
        _currentUser = currentUser;
        _apiNfeSync = apiNfeSync;
        _identityService = identityService;
    }

    public async Task<Result<EmpresaDto>> Handle(CriarEmpresaCommand request, CancellationToken cancellationToken)
    {
        string? adminUsuarioExistenteId = null;
        bool criarNovoAdmin = false;

        if (!string.IsNullOrWhiteSpace(request.AdminEmail))
        {
            var adminEmail = request.AdminEmail.Trim();
            bool existe = await _identityService.UsuarioExisteAsync(adminEmail);

            if (existe)
            {
                if (!request.VincularAdminExistente)
                    return Result<EmpresaDto>.Falha("Já existe um usuário com este e-mail. Marque 'Vincular usuário já existente' ou informe outro e-mail.");

                var todos = await _identityService.ObterTodosUsuariosAsync();
                adminUsuarioExistenteId = todos.FirstOrDefault(u => string.Equals(u.Email, adminEmail, StringComparison.OrdinalIgnoreCase)).Id;
                if (string.IsNullOrWhiteSpace(adminUsuarioExistenteId))
                    return Result<EmpresaDto>.Falha("Não foi possível localizar o usuário informado.");
            }
            else
            {
                if (request.VincularAdminExistente)
                    return Result<EmpresaDto>.Falha("Nenhum usuário encontrado com este e-mail para vincular.");

                if (string.IsNullOrWhiteSpace(request.AdminNome))
                    return Result<EmpresaDto>.Falha("Informe o nome completo do administrador da empresa.");

                if (string.IsNullOrWhiteSpace(request.AdminSenha) || request.AdminSenha.Length < 6)
                    return Result<EmpresaDto>.Falha("Informe uma senha inicial de pelo menos 6 caracteres para o administrador.");

                criarNovoAdmin = true;
            }
        }

        var empresa = new Empresa
        {
            RazaoSocial = request.RazaoSocial,
            Cnpj = request.Cnpj,
            NomeFantasia = request.NomeFantasia,
            InscricaoEstadual = request.InscricaoEstadual,
            InscricaoMunicipal = request.InscricaoMunicipal,
            Email = request.Email,
            Telefone = request.Telefone,
            Logradouro = request.Logradouro,
            Numero = request.Numero,
            Complemento = request.Complemento,
            Bairro = request.Bairro,
            Cidade = request.Cidade,
            Uf = request.Uf,
            CodigoIbgeMunicipio = request.CodigoIbgeMunicipio,
            Cep = request.Cep,
            RegimeTributario = request.RegimeTributario,
            MetodoCusteio = request.MetodoCusteio
        };

        _context.Empresas.Add(empresa);
        await _context.SaveChangesAsync(cancellationToken);

        if (criarNovoAdmin)
        {
            var (sucesso, novoUsuarioId, erros) = await _identityService.CriarUsuarioAsync(
                request.AdminEmail!.Trim(),
                request.AdminSenha!,
                request.AdminNome!.Trim());

            if (!sucesso || string.IsNullOrWhiteSpace(novoUsuarioId))
            {
                _context.Empresas.Remove(empresa);
                await _context.SaveChangesAsync(cancellationToken);
                return Result<EmpresaDto>.Falha(erros.Length > 0 ? erros : new[] { "Erro ao criar usuário administrador." });
            }

            await _identityService.AdicionarAoPapelAsync(novoUsuarioId, "Administrador");
            adminUsuarioExistenteId = novoUsuarioId;
        }
        else if (!string.IsNullOrWhiteSpace(adminUsuarioExistenteId))
        {
            await _identityService.AdicionarAoPapelAsync(adminUsuarioExistenteId, "Administrador");
        }

        // Vincular o usuário criador e o administrador da empresa
        var idsParaVincular = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(_currentUser.UsuarioId))
            idsParaVincular.Add(_currentUser.UsuarioId);
        if (!string.IsNullOrWhiteSpace(adminUsuarioExistenteId))
            idsParaVincular.Add(adminUsuarioExistenteId);

        if (idsParaVincular.Count > 0)
        {
            foreach (var uid in idsParaVincular)
            {
                _context.UsuarioEmpresas.Add(new UsuarioEmpresa
                {
                    UsuarioId = uid,
                    EmpresaId = empresa.Id
                });
            }
            await _context.SaveChangesAsync(cancellationToken);
        }

        await _apiNfeSync.SincronizarEmpresaAsync(empresa.Id, cancellationToken);

        return Result<EmpresaDto>.Ok(new EmpresaDto
        {
            Id = empresa.Id,
            RazaoSocial = empresa.RazaoSocial,
            NomeFantasia = empresa.NomeFantasia,
            Cnpj = empresa.Cnpj,
            Email = empresa.Email,
            Telefone = empresa.Telefone,
            Ativo = empresa.Ativo,
            CriadoEm = empresa.CriadoEm
        });
    }
}
