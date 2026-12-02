// [NEED-HUMAN-REVIEW]
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Base;

namespace BlazorEnterprise.Persistence.Services.Versioning;

/// <summary>
/// Default Guidewire-style Matcher driven by JSON profile <c>matchKeys</c>.
/// Compares each key property on <typeparamref name="TDomain"/> against the draft JSON payload.
/// </summary>
public class DefaultJsonEntityMatcher<TDomain> : IEntityMatcher<TDomain>
    where TDomain : BaseEntity, IVersionedEntity
{
    public virtual bool IsMatch(TDomain liveRow, JsonElement draftPayload, VersioningMergeProfile profile)
    {
        if (profile.MatchKeys.Count == 0) return false;

        foreach (var key in profile.MatchKeys)
        {
            var prop = typeof(TDomain).GetProperty(key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null) return false;

            if (!TryGetJsonPropertyIgnoreCase(draftPayload, key, out var draftVal))
            {
                return false;
            }

            var liveVal = prop.GetValue(liveRow);
            if (!ValuesEqual(liveVal, draftVal))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryGetJsonPropertyIgnoreCase(JsonElement obj, string propertyName, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in obj.EnumerateObject())
            {
                if (string.Equals(p.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    internal static bool ValuesEqual(object? liveVal, JsonElement draftVal)
    {
        if (liveVal == null && draftVal.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return true;
        if (liveVal == null || draftVal.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return false;

        if (liveVal is DateTime dt)
        {
            if (draftVal.ValueKind == JsonValueKind.String &&
                DateTime.TryParse(draftVal.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedDt))
            {
                return dt.Date == parsedDt.Date;
            }
            return false;
        }

        if (liveVal is Guid g)
        {
            return draftVal.ValueKind == JsonValueKind.String &&
                   Guid.TryParse(draftVal.GetString(), out var parsedG) &&
                   g == parsedG;
        }

        if (liveVal is Enum)
        {
            var liveStr = liveVal.ToString();
            var draftStr = draftVal.ValueKind == JsonValueKind.String ? draftVal.GetString() : draftVal.ToString();
            return string.Equals(liveStr, draftStr, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(Convert.ToInt32(liveVal, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture), draftStr, StringComparison.OrdinalIgnoreCase);
        }

        var liveText = Convert.ToString(liveVal, CultureInfo.InvariantCulture)?.Trim();
        var draftText = (draftVal.ValueKind == JsonValueKind.String ? draftVal.GetString() : draftVal.ToString())?.Trim();
        return string.Equals(liveText, draftText, StringComparison.OrdinalIgnoreCase);
    }
}
