using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace PaySync.Api.Common;

/// <summary>For an enum in the query: the binder also takes numbers and joins "A,B" into one value.</summary>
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
