using ERP.Domain.Core.Entities;
using ERP.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ERP.Infrastructure.Data;

/// <summary>
/// Serviço de Seed inicial do banco de dados.
/// Executado automaticamente no startup para garantir que a Empresa Padrão e o Usuário Admin existam.
/// </summary>
public static class DatabaseSeeder
{
    public static async Task SeedAsync(
        ApplicationDbContext context,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager)
    {
        // 1. Garantir que as migrations foram aplicadas
        if (context.Database.IsNpgsql())
        {
            await context.Database.MigrateAsync();
        }

        // 2. Permissões Iniciais
        var permissoesPadrao = new List<(string Codigo, string Modulo, string SubModulo, string Acao, string Descricao)>
        {
            ("Cadastros.Empresas.Visualizar", "Cadastros", "Empresas", "Visualizar", "Visualizar cadastro de empresas"),
            ("Cadastros.Empresas.Criar", "Cadastros", "Empresas", "Criar", "Criar novas empresas"),
            ("Cadastros.Empresas.Editar", "Cadastros", "Empresas", "Editar", "Editar dados das empresas"),
            ("Cadastros.Empresas.Excluir", "Cadastros", "Empresas", "Excluir", "Desativar empresas"),

            ("Cadastros.Clientes.Visualizar", "Cadastros", "Clientes", "Visualizar", "Visualizar clientes"),
            ("Cadastros.Clientes.Criar", "Cadastros", "Clientes", "Criar", "Criar clientes"),
            ("Cadastros.Clientes.Editar", "Cadastros", "Clientes", "Editar", "Editar clientes"),

            ("Financeiro.ContasPagar.Visualizar", "Financeiro", "ContasPagar", "Visualizar", "Visualizar contas a pagar"),
            ("Financeiro.ContasReceber.Visualizar", "Financeiro", "ContasReceber", "Visualizar", "Visualizar contas a receber"),

            ("Vendas.Orcamentos.Visualizar", "Vendas", "Orcamentos", "Visualizar", "Visualizar orçamentos"),
            ("Vendas.Orcamentos.Gerenciar", "Vendas", "Orcamentos", "Gerenciar", "Criar, editar e converter orçamentos"),
            ("Vendas.Pedidos.Visualizar", "Vendas", "Pedidos", "Visualizar", "Visualizar pedidos de venda"),
            ("Vendas.Pedidos.Gerenciar", "Vendas", "Pedidos", "Gerenciar", "Criar, aprovar e faturar pedidos de venda"),
            ("Vendas.Relatorios.Visualizar", "Vendas", "Relatorios", "Visualizar", "Visualizar relatórios e histórico de vendas"),

            ("Compras.Solicitacoes.Visualizar", "Compras", "Solicitacoes", "Visualizar", "Visualizar solicitações de compra"),
            ("Compras.Solicitacoes.Gerenciar", "Compras", "Solicitacoes", "Gerenciar", "Criar, aprovar e converter solicitações de compra"),
            ("Compras.Pedidos.Visualizar", "Compras", "Pedidos", "Visualizar", "Visualizar pedidos de compra"),
            ("Compras.Pedidos.Gerenciar", "Compras", "Pedidos", "Gerenciar", "Criar, aprovar e cancelar pedidos de compra"),
            ("Compras.Entradas.Visualizar", "Compras", "Entradas", "Visualizar", "Visualizar entradas de mercadorias"),
            ("Compras.Entradas.Gerenciar", "Compras", "Entradas", "Gerenciar", "Conferir e registrar entradas de mercadorias"),
            ("Compras.Relatorios.Visualizar", "Compras", "Relatorios", "Visualizar", "Visualizar histórico e comparativo de preços"),

            ("Estoque.Posicao.Visualizar", "Estoque", "Posicao", "Visualizar", "Visualizar posição de estoque"),

            ("Servicos.OrdensServico.Visualizar", "Servicos", "OrdensServico", "Visualizar", "Visualizar ordens de serviço"),
            ("Servicos.OrdensServico.Gerenciar", "Servicos", "OrdensServico", "Gerenciar", "Criar, editar, aprovar, faturar e cancelar ordens de serviço"),

            ("Crm.Visualizar", "Crm", "Crm", "Visualizar", "Visualizar leads, oportunidades e atividades do CRM"),
            ("Crm.Gerenciar", "Crm", "Crm", "Gerenciar", "Criar, editar, converter leads e gerenciar funil de vendas"),

            ("Vendas.Comissoes.Visualizar", "Vendas", "Comissoes", "Visualizar", "Visualizar vendedores, regras e comissões"),
            ("Vendas.Comissoes.Gerenciar", "Vendas", "Comissoes", "Gerenciar", "Gerenciar vendedores, regras, aprovar e pagar comissões"),

            ("Contratos.Visualizar", "Contratos", "Contratos", "Visualizar", "Visualizar contratos recorrentes, faturamentos e reajustes"),
            ("Contratos.Gerenciar", "Contratos", "Contratos", "Gerenciar", "Criar, editar, faturar, reajustar e renovar contratos recorrentes"),

            ("Pdv.Operar", "Pdv", "Pdv", "Operar", "Operar PDV, pré-vendas, abertura e fechamento de caixa"),
            ("Pdv.Gerenciar", "Pdv", "Pdv", "Gerenciar", "Gerenciar terminais PDV e cancelar vendas"),

            ("Fiscal.NFe.Visualizar", "Fiscal", "NFe", "Visualizar", "Visualizar notas fiscais"),
            ("Fiscal.NFe.Gerenciar", "Fiscal", "NFe", "Gerenciar", "Criar, emitir, cancelar e gerenciar notas fiscais"),
            ("Fiscal.Regras.Gerenciar", "Fiscal", "Regras", "Gerenciar", "Gerenciar regras tributárias e regimes fiscais"),
            ("Fiscal.Certificados.Gerenciar", "Fiscal", "Certificados", "Gerenciar", "Gerenciar certificados digitais A1"),
            ("Fiscal.Tabelas.Visualizar", "Fiscal", "Tabelas", "Visualizar", "Consultar tabelas NCM e CFOP"),
            ("Contabilidade.Eventos.Visualizar", "Contabilidade", "Eventos", "Visualizar", "Visualizar eventos contábeis"),

            ("Admin.Usuarios.Gerenciar", "Admin", "Usuarios", "Gerenciar", "Gerenciar usuários e permissões do sistema")
        };

        foreach (var p in permissoesPadrao)
        {
            if (!await context.Permissoes.AnyAsync(x => x.Codigo == p.Codigo))
            {
                context.Permissoes.Add(new Permissao
                {
                    Codigo = p.Codigo,
                    Modulo = p.Modulo,
                    SubModulo = p.SubModulo,
                    Acao = p.Acao,
                    Descricao = p.Descricao,
                    Ativo = true
                });
            }
        }
        await context.SaveChangesAsync();

        // 3. Papéis Iniciais (Admin / Operador)
        string adminRoleName = "Administrador";
        if (!await roleManager.RoleExistsAsync(adminRoleName))
        {
            await roleManager.CreateAsync(new IdentityRole(adminRoleName));
        }

        var adminRole = await roleManager.FindByNameAsync(adminRoleName);
        if (adminRole != null)
        {
            var todasPermissoes = await context.Permissoes.ToListAsync();
            foreach (var perm in todasPermissoes)
            {
                if (!await context.PapelPermissoes.AnyAsync(pp => pp.PapelId == adminRole.Id && pp.PermissaoId == perm.Id))
                {
                    context.PapelPermissoes.Add(new PapelPermissao
                    {
                        PapelId = adminRole.Id,
                        PermissaoId = perm.Id
                    });
                }
            }
            await context.SaveChangesAsync();
        }

        string operadorPdvRoleName = "OperadorPdv";
        if (!await roleManager.RoleExistsAsync(operadorPdvRoleName))
        {
            await roleManager.CreateAsync(new IdentityRole(operadorPdvRoleName));
        }

        var operadorPdvRole = await roleManager.FindByNameAsync(operadorPdvRoleName);
        if (operadorPdvRole != null)
        {
            var permPdvOperar = await context.Permissoes.FirstOrDefaultAsync(p => p.Codigo == "Pdv.Operar");
            if (permPdvOperar != null &&
                !await context.PapelPermissoes.AnyAsync(pp => pp.PapelId == operadorPdvRole.Id && pp.PermissaoId == permPdvOperar.Id))
            {
                context.PapelPermissoes.Add(new PapelPermissao
                {
                    PapelId = operadorPdvRole.Id,
                    PermissaoId = permPdvOperar.Id
                });
                await context.SaveChangesAsync();
            }
        }

        // 4. Empresa Padrão
        Empresa? empresaPadrao = await context.Empresas.IgnoreQueryFilters().FirstOrDefaultAsync();
        if (empresaPadrao == null)
        {
            empresaPadrao = new Empresa
            {
                RazaoSocial = "Empresa Matriz Padrão S.A.",
                NomeFantasia = "ERP Matriz",
                Cnpj = "00.000.000/0001-91",
                Email = "contato@empresa.com.br",
                Telefone = "(11) 99999-9999",
                Cidade = "São Paulo",
                Uf = "SP",
                MetodoCusteio = "CustoMedio",
                RegimeTributario = "SimplesNacional",
                Ativo = true,
                CriadoEm = DateTime.UtcNow
            };
            context.Empresas.Add(empresaPadrao);
            await context.SaveChangesAsync();
        }

        // 5. Usuário Admin Padrão
        string adminEmail = "admin@erp.com";
        var adminUser = await userManager.FindByEmailAsync(adminEmail);
        if (adminUser == null)
        {
            adminUser = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                NomeCompleto = "Administrador do Sistema",
                Ativo = true,
                CriadoEm = DateTime.UtcNow
            };

            var result = await userManager.CreateAsync(adminUser, "Admin@123");
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(adminUser, adminRoleName);

                // Vincular Admin à Empresa Padrão
                context.UsuarioEmpresas.Add(new UsuarioEmpresa
                {
                    UsuarioId = adminUser.Id,
                    EmpresaId = empresaPadrao.Id,
                    Ativo = true
                });
                await context.SaveChangesAsync();
            }
        }

        // 6. Seed de Unidades de Medida
        if (!await context.UnidadesMedida.IgnoreQueryFilters().AnyAsync())
        {
            var unidades = new[]
            {
                ("UN", "Unidade"),
                ("PC", "Peça"),
                ("CX", "Caixa"),
                ("KG", "Quilograma"),
                ("G", "Grama"),
                ("L", "Litro"),
                ("ML", "Mililitro"),
                ("M", "Metro"),
                ("M2", "Metro Quadrado"),
                ("M3", "Metro Cúbico"),
                ("H", "Hora"),
                ("DI", "Diária"),
            };

            foreach (var (sigla, descricao) in unidades)
            {
                context.UnidadesMedida.Add(new Domain.Core.Entities.Cadastros.UnidadeMedida
                {
                    Sigla = sigla,
                    Descricao = descricao,
                    EmpresaId = empresaPadrao.Id,
                    Ativo = true,
                    CriadoEm = DateTime.UtcNow
                });
            }
            await context.SaveChangesAsync();
        }

        // 7. Seed de Categorias
        if (!await context.Categorias.IgnoreQueryFilters().AnyAsync())
        {
            var categoriasProdutos = new[] { "Eletrônicos", "Alimentos e Bebidas", "Vestuário", "Ferramentas", "Matéria Prima", "Embalagens" };
            var categoriasServicos = new[] { "Manutenção", "Consultoria", "Instalação", "Treinamento", "Transporte" };

            foreach (var nome in categoriasProdutos)
            {
                context.Categorias.Add(new Domain.Core.Entities.Cadastros.Categoria
                {
                    Nome = nome,
                    Tipo = Domain.Core.Enums.TipoCategoria.Produto,
                    Nivel = 1,
                    EmpresaId = empresaPadrao.Id,
                    Ativo = true,
                    CriadoEm = DateTime.UtcNow
                });
            }

            foreach (var nome in categoriasServicos)
            {
                context.Categorias.Add(new Domain.Core.Entities.Cadastros.Categoria
                {
                    Nome = nome,
                    Tipo = Domain.Core.Enums.TipoCategoria.Servico,
                    Nivel = 1,
                    EmpresaId = empresaPadrao.Id,
                    Ativo = true,
                    CriadoEm = DateTime.UtcNow
                });
            }
            await context.SaveChangesAsync();
        }

        // 8. Seed do Módulo Financeiro (Bancos, Formas de Pagamento, Centros de Custo, Plano de Contas, Caixas)
        await DbInitializerFinanceiro.SeedFinanceiroAsync(context);

        // 9. Seed do Módulo de Estoque (Depósito Padrão e Saldos Iniciais)
        await DbInitializerEstoque.SeedEstoqueAsync(context);

        // 10. Seed do Módulo Fiscal (CFOPs, NCMs, Regimes e Regras Tributárias)
        await DbInitializerFiscal.SeedFiscalAsync(context);
    }
}
