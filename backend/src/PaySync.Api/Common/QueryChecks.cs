using Microsoft.AspNetCore.Mvc;

namespace PaySync.Api.Common;

internal static class QueryChecks
{
    // Binder boş değeri yok sayar, tekrarın ilkini alır; filtre sessizce genişlerdi.
    public static void RequireSingleValues(this ControllerBase controller, params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (controller.Request.Query.TryGetValue(name, out var values)
                && (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])))
            {
                controller.ModelState.AddModelError(name, "The parameter must have exactly one value.");
            }
        }
    }

    // Binder'ın tersine boş veya tekrarlanan cursor'ı da verir; o da geçersiz cursor'dır.
    public static string? ReadCursor(this ControllerBase controller) =>
        controller.Request.Query.TryGetValue("cursor", out var sent) ? sent.ToString() : null;
}
