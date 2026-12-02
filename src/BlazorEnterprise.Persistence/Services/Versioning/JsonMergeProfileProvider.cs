// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Contracts.Versioning;

namespace BlazorEnterprise.Persistence.Services.Versioning;

/// <summary>
/// Loads per-entity allowlist merge profiles from VersioningMergeProfiles.json (with built-in defaults).
/// </summary>
public sealed class JsonMergeProfileProvider : IMergeProfileProvider
{
    private readonly Dictionary<string, VersioningMergeProfile> _profiles;

    public JsonMergeProfileProvider(string? jsonFilePath = null)
    {
        _profiles = new Dictionary<string, VersioningMergeProfile>(StringComparer.OrdinalIgnoreCase);

        var path = jsonFilePath ?? Path.Combine(AppContext.BaseDirectory, "Services", "Versioning", "VersioningMergeProfiles.json");
        if (File.Exists(path))
        {
            LoadFromJson(File.ReadAllText(path));
        }
        else
        {
            LoadBuiltInDefaults();
        }
    }

    private void LoadFromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Name.StartsWith('_')) continue;
            if (prop.Value.ValueKind != JsonValueKind.Object) continue;

            var matchKeys = prop.Value.TryGetProperty("matchKeys", out var mk)
                ? mk.EnumerateArray().Select(e => e.GetString()!).Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
                : [];
            var compareAndOverwrite = prop.Value.TryGetProperty("compareAndOverwrite", out var co)
                ? co.EnumerateArray().Select(e => e.GetString()!).Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
                : [];

            _profiles[prop.Name] = new VersioningMergeProfile
            {
                EntityType = prop.Name,
                MatchKeys = matchKeys,
                CompareAndOverwrite = compareAndOverwrite
            };
        }
    }

    private void LoadBuiltInDefaults()
    {
        _profiles["CalendarEntity"] = new VersioningMergeProfile
        {
            EntityType = "CalendarEntity",
            MatchKeys = ["Title", "EntryType"],
            CompareAndOverwrite = ["Title", "StartDate", "EndDate", "Status", "OwnerEmails"]
        };
        _profiles["ResourceAllocationEntity"] = new VersioningMergeProfile
        {
            EntityType = "ResourceAllocationEntity",
            MatchKeys = ["ProjectResourceId", "AllocationDate"],
            CompareAndOverwrite = ["AllocationPercentage"]
        };
        _profiles["ResourceRateEntity"] = new VersioningMergeProfile
        {
            EntityType = "ResourceRateEntity",
            MatchKeys = ["ProjectResourceId"],
            CompareAndOverwrite = ["HourlyRate", "CurrencyCode", "EffectiveFromDate", "EffectiveToDate"]
        };
    }

    public VersioningMergeProfile GetProfile(string entityType)
    {
        if (_profiles.TryGetValue(entityType, out var profile))
        {
            return profile;
        }
        throw new KeyNotFoundException($"No VersioningMergeProfile configured for entity type '{entityType}'.");
    }

    public bool TryGetProfile(string entityType, out VersioningMergeProfile? profile) =>
        _profiles.TryGetValue(entityType, out profile);
}
