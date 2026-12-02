// [NEED-HUMAN-REVIEW]
using FluentValidation;

namespace BlazorEnterprise.Core.Domain.Versioning;

public class VersionedHeaderEntityValidator : AbstractValidator<VersionedHeaderEntity>
{
    public VersionedHeaderEntityValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
        RuleFor(x => x.FeatureType).IsInEnum();
        RuleFor(x => x.ScopeLevel).IsInEnum();
        RuleFor(x => x.Source).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.VerNum).GreaterThan(0);
        RuleFor(x => x.Name).MaximumLength(200).When(x => !string.IsNullOrWhiteSpace(x.Name));
        RuleFor(x => x.OwnerUserId).NotEmpty().MaximumLength(256);
    }
}
