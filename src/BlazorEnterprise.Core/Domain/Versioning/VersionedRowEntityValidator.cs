// [NEED-HUMAN-REVIEW]
using FluentValidation;

namespace BlazorEnterprise.Core.Domain.Versioning;

public class VersionedRowEntityValidator : AbstractValidator<VersionedRowEntity>
{
    public VersionedRowEntityValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
        RuleFor(x => x.VersionedHeaderId).NotEmpty();
        RuleFor(x => x.EntityType).NotEmpty().MaximumLength(128);
        RuleFor(x => x.ChangeType).IsInEnum();
        RuleFor(x => x.PayloadJson).NotEmpty();
        RuleFor(x => x.VerNum).GreaterThan(0);
    }
}
