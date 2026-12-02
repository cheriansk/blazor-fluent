// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Versioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlazorEnterprise.Persistence.Configurations.Versioning;

public class VersionedRowEntityConfiguration : IEntityTypeConfiguration<VersionedRowEntity>
{
    public void Configure(EntityTypeBuilder<VersionedRowEntity> builder)
    {
        builder.ToTable("VersionedRows", EntitySchemas.app.ToString());
        builder.HasKey(x => x.Id);

        builder.Property(x => x.TenantId).HasColumnOrder(0).IsRequired();
        builder.Property(x => x.VersionedHeaderId).IsRequired();
        builder.Property(x => x.EntityType).HasMaxLength(128).IsRequired();
        builder.Property(x => x.ChangeType).IsRequired().HasConversion<int>();
        builder.Property(x => x.PayloadJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.BaseSnapshotJson).HasColumnType("jsonb").IsRequired(false);
        builder.Property(x => x.FieldDecisionsJson).HasColumnType("jsonb").IsRequired(false);
        builder.Property(x => x.RelId).IsRequired();
        builder.Property(x => x.VerNum).IsRequired();
        builder.Property(x => x.ParentRowId).IsRequired();
        builder.Property(x => x.DeletedBy).HasMaxLength(256).IsRequired(false);

        builder.HasIndex(x => x.VersionedHeaderId)
            .HasDatabaseName("IX_VersionedRows_VersionedHeaderId");

        builder.HasIndex(x => new { x.VersionedHeaderId, x.DomainRowId })
            .HasDatabaseName("IX_VersionedRows_Header_DomainRow");

        builder.HasIndex(x => x.RelId)
            .HasDatabaseName("IX_VersionedRows_RelId");
    }
}
