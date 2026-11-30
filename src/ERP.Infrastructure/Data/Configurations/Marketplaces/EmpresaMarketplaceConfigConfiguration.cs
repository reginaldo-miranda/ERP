using ERP.Domain.Core.Entities.Marketplaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Infrastructure.Data.Configurations.Marketplaces;

public class EmpresaMarketplaceConfigConfiguration : IEntityTypeConfiguration<EmpresaMarketplaceConfig>
{
    public void Configure(EntityTypeBuilder<EmpresaMarketplaceConfig> builder)
    {
        builder.ToTable("EmpresaMarketplaceConfigs");
        builder.HasIndex(e => e.EmpresaId).IsUnique();
        builder.Property(e => e.TenantId).HasMaxLength(100).IsRequired();
        builder.Property(e => e.TenantName).HasMaxLength(200).IsRequired();
        builder.Property(e => e.ApiKey).HasMaxLength(256).IsRequired();
    }
}
