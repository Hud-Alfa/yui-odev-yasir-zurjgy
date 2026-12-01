using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PaySync.Api.Common;

internal static class AmountText
{
    public const string Pattern = @"(0|[1-9][0-9]{0,16})(\.[0-9]{1,2})?";

    // Yalnızca Pattern'e uyan metin için.
    public static decimal Parse(string amount) =>
        decimal.Parse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    [return: NotNullIfNotNull(nameof(amount))]
    public static string? Format(decimal? amount) => amount?.ToString("F2", CultureInfo.InvariantCulture);
}
