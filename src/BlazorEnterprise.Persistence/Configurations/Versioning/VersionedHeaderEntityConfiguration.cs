// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Versioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BlazorEnterprise.Persistence.Configurations.Versioning;

public class VersionedHeaderEntityConfiguration : IEntityTypeConfiguration<VersionedHeaderEntity>
{
    public void Configure(EntityTypeBuilder<VersionedHeaderEntity> builder)
    {
        builder.ToTable("VersionedHeaders", EntitySchemas.app.ToString());
        builder.HasKey(x => x.Id);

        builder.Property(x => x.TenantId).HasColumnOrder(0).IsRequired();
        builder.Property(x => x.FeatureType).IsRequired().HasConversion<int>();
        builder.Property(x => x.ScopeLevel).IsRequired().HasConversion<int>();
        builder.Property(x => x.Source).IsRequired().HasConversion<int>();
        builder.Property(x => x.Status).IsRequired().HasConversion<int>();
        builder.Property(x => x.VerNum).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(200).IsRequired(false);
        builder.Property(x => x.OwnerUserId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.FinalizedBy).HasMaxLength(256).IsRequired(false);
        builder.Property(x => x.DeletedBy).HasMaxLength(256).IsRequired(false);

        builder.HasIndex(x => new { x.TenantId, x.FeatureType, x.ProgramId, x.ProjectId })
            .HasDatabaseName("IX_VersionedHeaders_Scope");

        // Enforce at most 1 Open draft per (TenantId, FeatureType, ProgramId, ProjectId)
        builder.HasIndex(x => new { x.TenantId, x.FeatureType, x.ProgramId, x.ProjectId })
            .IsUnique()
            .HasFilter("\"Status\" = 1 AND \"IsDeleted\" = false")
            .HasDatabaseName("UX_VersionedHeaders_OneOpenDraftPerScope");

        builder.HasIndex(x => x.RetentionUntilUtc)
            .HasDatabaseName("IX_VersionedHeaders_RetentionUntilUtc");
    }
}
