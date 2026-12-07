using FactoryLab.Contracts.Api;
using FactoryLab.SharedKernel;
using FastEndpoints;
using FluentValidation;

namespace FactoryLab.Modules.Factory.Features;

internal static class Rules
{
    public static IRuleBuilderOptions<T, string> TopicSafe<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(TopicSafeCode.IsValid).WithMessage("code " + TopicSafeCode.Rule);

    public static IRuleBuilderOptions<T, string> DisplayName<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(200);
}

internal sealed class CreateFactoryValidator : Validator<CreateFactoryRequest>
{
    public CreateFactoryValidator()
    {
        RuleFor(x => x.Code).TopicSafe();
        RuleFor(x => x.Name).DisplayName();
    }
}

internal sealed class CreateLineValidator : Validator<CreateLineRequest>
{
    public CreateLineValidator()
    {
        RuleFor(x => x.Code).TopicSafe();
        RuleFor(x => x.Name).DisplayName();
    }
}

internal sealed class CreateStationValidator : Validator<CreateStationRequest>
{
    public CreateStationValidator()
    {
        RuleFor(x => x.Code).TopicSafe();
        RuleFor(x => x.Name).DisplayName();
    }
}

internal sealed class RenameValidator : Validator<RenameRequest>
{
    public RenameValidator() => RuleFor(x => x.Name).DisplayName();
}
