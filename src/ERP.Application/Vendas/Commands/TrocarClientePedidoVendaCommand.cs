using ERP.Application.Common.Interfaces;
using ERP.Application.Common.Models;
using ERP.Domain.Core.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Application.Vendas.Commands;

public record TrocarClientePedidoVendaCommand(int PedidoVendaId, int NovoClienteId) : IRequest<Result<bool>>;

public class TrocarClientePedidoVendaCommandHandler : IRequestHandler<TrocarClientePedidoVendaCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentEmpresaService _currentEmpresaService;

    public TrocarClientePedidoVendaCommandHandler(
        IApplicationDbContext context,
        ICurrentEmpresaService currentEmpresaService)
    {
        _context = context;
        _currentEmpresaService = currentEmpresaService;
    }

    public async Task<Result<bool>> Handle(TrocarClientePedidoVendaCommand request, CancellationToken cancellationToken)
    {
        int empresaId = _currentEmpresaService.EmpresaId
            ?? throw new InvalidOperationException("Empresa ativa não identificada.");

        var pedido = await _context.PedidosVenda
            .FirstOrDefaultAsync(p => p.Id == request.PedidoVendaId && p.EmpresaId == empresaId, cancellationToken);

        if (pedido == null)
            return Result<bool>.Falha($"Pedido de Venda #{request.PedidoVendaId} não encontrado.");

        if (pedido.Status == StatusPedidoVenda.Cancelado)
            return Result<bool>.Falha("Não é possível trocar o cliente de um pedido cancelado.");

        var novoCliente = await _context.Clientes
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.NovoClienteId && c.EmpresaId == empresaId && c.Ativo, cancellationToken);

        if (novoCliente == null)
            return Result<bool>.Falha("Cliente selecionado não encontrado ou inativo.");

        int clienteAnteriorId = pedido.ClienteId;
        pedido.ClienteId = novoCliente.Id;

        if (clienteAnteriorId != novoCliente.Id)
        {
            var contas = await _context.ContasReceber
                .Where(c => c.EmpresaId == empresaId
                    && c.ClienteId == clienteAnteriorId
                    && c.NumeroDocumento == pedido.Numero)
                .ToListAsync(cancellationToken);

            foreach (var conta in contas)
            {
                conta.ClienteId = novoCliente.Id;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }
}
