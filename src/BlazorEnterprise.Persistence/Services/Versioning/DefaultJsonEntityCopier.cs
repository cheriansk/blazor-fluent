// [NEED-HUMAN-REVIEW]
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Base;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Persistence.Services.Versioning;

/// <summary>
/// Default Guidewire-style Copier driven by JSON profile <c>compareAndOverwrite</c> (fail-closed allowlist).
/// Any property not in <c>compareAndOverwrite</c> is automatically ignored.
/// </summary>
public class DefaultJsonEntityCopier<TDomain> : IEntityCopier<TDomain>
    where TDomain : BaseEntity, IVersionedEntity
{
    public virtual IReadOnlyList<FieldDiffDto> ComputeDiff(
        TDomain liveRow,
        JsonElement draftPayload,
        VersioningMergeProfile profile,
        IReadOnlyDictionary<string, bool>? existingDecisions = null)
    {
        var diffs = new List<FieldDiffDto>();

        foreach (var fieldName in profile.CompareAndOverwrite)
        {
            var prop = typeof(TDomain).GetProperty(fieldName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null) continue;

            if (!DefaultJsonEntityMatcher<TDomain>.TryGetJsonPropertyIgnoreCase(draftPayload, fieldName, out var draftVal))
                continue;

            var liveVal = prop.GetValue(liveRow);
            if (!DefaultJsonEntityMatcher<TDomain>.ValuesEqual(liveVal, draftVal))
            {
                var approved = existingDecisions != null && existingDecisions.TryGetValue(fieldName, out var dec) && dec;
                diffs.Add(new FieldDiffDto
                {
                    FieldName = prop.Name,
                    LiveValue = FormatValue(liveVal),
                    DraftValue = draftVal.ValueKind == JsonValueKind.String ? draftVal.GetString() : draftVal.ToString(),
                    IsApproved = approved
                });
            }
        }

        return diffs;
    }

    public virtual void CopyApprovedFields(
        TDomain targetLiveRow,
        JsonElement draftPayload,
        VersioningMergeProfile profile,
        MergeModeEnum mode,
        IReadOnlyDictionary<string, bool>? fieldDecisions = null)
    {
        foreach (var fieldName in profile.CompareAndOverwrite)
        {
            if (mode == MergeModeEnum.MergeOneByOne)
            {
                if (fieldDecisions == null || !fieldDecisions.TryGetValue(fieldName, out var approved) || !approved)
                {
                    continue;
                }
            }

            var prop = typeof(TDomain).GetProperty(fieldName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null || !prop.CanWrite) continue;

            if (!DefaultJsonEntityMatcher<TDomain>.TryGetJsonPropertyIgnoreCase(draftPayload, fieldName, out var draftVal))
                continue;

            var converted = ConvertJsonValue(draftVal, prop.PropertyType);
            prop.SetValue(targetLiveRow, converted);
        }
    }

    private static string? FormatValue(object? value) => value switch
    {
        null => null,
        DateTime dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    private static object? ConvertJsonValue(JsonElement element, Type targetType)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying == typeof(string))
            return element.ValueKind == JsonValueKind.String ? element.GetString() : element.ToString();

        if (underlying == typeof(DateTime))
        {
            var str = element.GetString();
            if (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            {
                return dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }
            return DateTime.UtcNow;
        }

        if (underlying == typeof(Guid))
            return Guid.TryParse(element.GetString(), out var g) ? g : Guid.Empty;

        if (underlying == typeof(int))
            return element.ValueKind == JsonValueKind.Number ? element.GetInt32() : int.Parse(element.GetString()!, CultureInfo.InvariantCulture);

        if (underlying == typeof(decimal))
            return element.ValueKind == JsonValueKind.Number ? element.GetDecimal() : decimal.Parse(element.GetString()!, CultureInfo.InvariantCulture);

        if (underlying == typeof(bool))
            return element.ValueKind == JsonValueKind.True || (element.ValueKind == JsonValueKind.String && bool.Parse(element.GetString()!));

        if (underlying.IsEnum)
        {
            var enumOptions = new JsonSerializerOptions
            {
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            };
            return JsonSerializer.Deserialize(element.GetRawText(), underlying, enumOptions);
        }

        return JsonSerializer.Deserialize(element.GetRawText(), targetType);
    }
}
