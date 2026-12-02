// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Domain.Base;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Contracts.Versioning;

/// <summary>
/// Guidewire-style Copier contract: computes field-level diffs and selectively copies approved fields
/// from a draft payload into a live domain entity based on the entity's allowlist merge profile.
/// </summary>
public interface IEntityCopier<in TDomain> where TDomain : BaseEntity, IVersionedEntity
{
    IReadOnlyList<FieldDiffDto> ComputeDiff(
        TDomain liveRow,
        JsonElement draftPayload,
        VersioningMergeProfile profile,
        IReadOnlyDictionary<string, bool>? existingDecisions = null);

    void CopyApprovedFields(
        TDomain targetLiveRow,
        JsonElement draftPayload,
        VersioningMergeProfile profile,
        MergeModeEnum mode,
        IReadOnlyDictionary<string, bool>? fieldDecisions = null);
}
