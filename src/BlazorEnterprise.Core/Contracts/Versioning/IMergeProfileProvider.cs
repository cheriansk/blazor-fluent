// [NEED-HUMAN-REVIEW]
namespace BlazorEnterprise.Core.Contracts.Versioning;

/// <summary>
/// Provides per-entity allowlist merge profiles loaded from VersioningMergeProfiles.json.
/// </summary>
public interface IMergeProfileProvider
{
    VersioningMergeProfile GetProfile(string entityType);
    bool TryGetProfile(string entityType, out VersioningMergeProfile? profile);
}
