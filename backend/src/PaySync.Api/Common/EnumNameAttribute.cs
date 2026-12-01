using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace PaySync.Api.Common;

/// <summary>Sorgudaki enum için: binder sayıyı da kabul eder ve "A,B"yi tek değerde birleştirir.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class EnumNameAttribute : Attribute, IModelValidator
{
    public IEnumerable<ModelValidationResult> Validate(ModelValidationContext context)
    {
        var text = context.ActionContext.HttpContext.Request.Query[context.ModelMetadata.ParameterName!].ToString();
        return context.Model is null || text.Equals(context.Model.ToString(), StringComparison.OrdinalIgnoreCase)
            ? []
            : [new ModelValidationResult(memberName: null, "The value must be one of the names.")];
    }
}
