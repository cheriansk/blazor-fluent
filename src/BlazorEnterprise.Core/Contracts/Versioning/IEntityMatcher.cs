// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Domain.Base;

namespace BlazorEnterprise.Core.Contracts.Versioning;

/// <summary>
/// Guidewire-style Matcher contract: determines whether a draft payload matches an existing live domain entity.
/// </summary>
public interface IEntityMatcher<in TDomain> where TDomain : BaseEntity, IVersionedEntity
{
    bool IsMatch(TDomain liveRow, JsonElement draftPayload, VersioningMergeProfile profile);
}
