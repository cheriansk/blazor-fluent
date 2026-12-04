// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Versioning;
using BlazorEnterprise.Persistence.Context;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Persistence.Services.Versioning;

/// <summary>
/// Persistence-layer plugin adapter that decouples <see cref="VersioningService"/> from specific domain entities.
/// Adding any new <c>IVersionedEntity</c> feature only requires implementing this adapter and registering it in DI.
/// </summary>
public interface IPersistenceVersionedEntityAdapter
{
    bool CanHandle(VersionedFeatureTypeEnum featureType);
    string EntityTypeName { get; }

    Task PopulateDraftRowsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<DraftRowInputDto>? inputRows,
        VersioningMergeProfile profile,
        CancellationToken ct = default);

    Task<IReadOnlyList<VersionedRowDiffDto>> ComputeDraftDiffsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<VersionedRowEntity> draftRows,
        VersioningMergeProfile profile,
        CancellationToken ct = default);

    Task<int> ApplyDraftRowsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<VersionedRowEntity> draftRows,
        VersioningMergeProfile profile,
        MergeModeEnum mergeMode,
        DateTime now,
        CancellationToken ct = default);
}
