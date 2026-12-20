using ERP.Domain.Core.Entities.Marketplaces;
using ERP.Domain.Core.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Infrastructure.Data.Configurations.Marketplaces;

public class PedidoMarketplaceImportadoConfiguration : IEntityTypeConfiguration<PedidoMarketplaceImportado>
{
    public void Configure(EntityTypeBuilder<PedidoMarketplaceImportado> builder)
    {
        builder.ToTable("PedidosMarketplaceImportados");
        builder.HasIndex(e => new { e.EmpresaId, e.ConnectionId, e.ExternalOrderId }).IsUnique();
        builder.HasIndex(e => new { e.EmpresaId, e.PedidoVendaId });
        builder.HasIndex(e => new { e.EmpresaId, e.StatusExpedicao });

        builder.Property(e => e.ConnectionId).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Channel).HasMaxLength(50).IsRequired();
        builder.Property(e => e.ExternalOrderId).HasMaxLength(120).IsRequired();

        builder.Property(e => e.StatusCanal).HasMaxLength(100);
        builder.Property(e => e.ExternalInvoiceId).HasMaxLength(100);
        builder.Property(e => e.ErroEnvioNotaFiscal).HasMaxLength(500);
        builder.Property(e => e.CodigoRastreio).HasMaxLength(120);
        builder.Property(e => e.Transportadora).HasMaxLength(120);
        builder.Property(e => e.UrlRastreio).HasMaxLength(500);
        builder.Property(e => e.MotivoAlerta).HasMaxLength(500);
        builder.Property(e => e.StatusExpedicao).HasDefaultValue(StatusExpedicaoMarketplace.Pendente);

        builder.HasOne(e => e.PedidoVenda)
            .WithMany()
            .HasForeignKey(e => e.PedidoVendaId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.NotaFiscal)
            .WithMany()
            .HasForeignKey(e => e.NotaFiscalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
