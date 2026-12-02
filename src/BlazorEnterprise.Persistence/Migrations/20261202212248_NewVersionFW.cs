using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlazorEnterprise.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202212248_NewVersionFW : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "VersionedHeaders",
            schema: "app",
            columns: table => new
            {
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FeatureType = table.Column<int>(type: "integer", nullable: false),
                ScopeLevel = table.Column<int>(type: "integer", nullable: false),
                Source = table.Column<int>(type: "integer", nullable: false),
                SourceImportFileId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceStagedImportId = table.Column<Guid>(type: "uuid", nullable: true),
                VerNum = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                OwnerUserId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                FinalizedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                FinalizedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                RetentionUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                DeletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DeletedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Updated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Level = table.Column<int>(type: "integer", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                ProjectId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VersionedHeaders", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "VersionedRows",
            schema: "app",
            columns: table => new
            {
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                VersionedHeaderId = table.Column<Guid>(type: "uuid", nullable: false),
                EntityType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DomainRowId = table.Column<Guid>(type: "uuid", nullable: true),
                ParentVersionedRowId = table.Column<Guid>(type: "uuid", nullable: true),
                ChangeType = table.Column<int>(type: "integer", nullable: false),
                PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                BaseSnapshotJson = table.Column<string>(type: "jsonb", nullable: true),
                FieldDecisionsJson = table.Column<string>(type: "jsonb", nullable: true),
                RelId = table.Column<Guid>(type: "uuid", nullable: false),
                VerNum = table.Column<int>(type: "integer", nullable: false),
                ParentRowId = table.Column<Guid>(type: "uuid", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                DeletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DeletedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Updated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Level = table.Column<int>(type: "integer", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                ProjectId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VersionedRows", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_VersionedHeaders_RetentionUntilUtc",
            schema: "app",
            table: "VersionedHeaders",
            column: "RetentionUntilUtc");

        migrationBuilder.CreateIndex(
            name: "IX_VersionedHeaders_TenantId",
            schema: "app",
            table: "VersionedHeaders",
            column: "TenantId");

        migrationBuilder.CreateIndex(
            name: "UX_VersionedHeaders_OneOpenDraftPerScope",
            schema: "app",
            table: "VersionedHeaders",
            columns: new[] { "TenantId", "FeatureType", "ProgramId", "ProjectId" },
            unique: true,
            filter: "\"Status\" = 1 AND \"IsDeleted\" = false");

        migrationBuilder.CreateIndex(
            name: "IX_VersionedRows_Header_DomainRow",
            schema: "app",
            table: "VersionedRows",
            columns: new[] { "VersionedHeaderId", "DomainRowId" });

        migrationBuilder.CreateIndex(
            name: "IX_VersionedRows_RelId",
            schema: "app",
            table: "VersionedRows",
            column: "RelId");

        migrationBuilder.CreateIndex(
            name: "IX_VersionedRows_TenantId",
            schema: "app",
            table: "VersionedRows",
            column: "TenantId");

        migrationBuilder.CreateIndex(
            name: "IX_VersionedRows_VersionedHeaderId",
            schema: "app",
            table: "VersionedRows",
            column: "VersionedHeaderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "VersionedHeaders",
            schema: "app");

        migrationBuilder.DropTable(
            name: "VersionedRows",
            schema: "app");
    }
}
