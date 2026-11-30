using ERP.Domain.Core.Entities.Marketplaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Infrastructure.Data.Configurations.Marketplaces;

public class PedidoMarketplaceImportadoConfiguration : IEntityTypeConfiguration<PedidoMarketplaceImportado>
{
    public void Configure(EntityTypeBuilder<PedidoMarketplaceImportado> builder)
    {
        builder.ToTable("PedidosMarketplaceImportados");
        builder.HasIndex(e => new { e.EmpresaId, e.ConnectionId, e.ExternalOrderId }).IsUnique();
        builder.Property(e => e.ConnectionId).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Channel).HasMaxLength(50).IsRequired();
        builder.Property(e => e.ExternalOrderId).HasMaxLength(120).IsRequired();

        builder.HasOne(e => e.PedidoVenda)
            .WithMany()
            .HasForeignKey(e => e.PedidoVendaId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
