using Microsoft.AspNetCore.Mvc;

namespace PaySync.Api.Common;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
internal sealed class ProblemResponseAttribute : ProducesResponseTypeAttribute
{
    public ProblemResponseAttribute(int status, string code, string meaning)
        : base(
            status == StatusCodes.Status400BadRequest ? typeof(ValidationProblemDetails) : typeof(ProblemDetails),
            status,
            ApiProblem.ContentType) =>
        Description = $"{code}: {meaning}";
}
