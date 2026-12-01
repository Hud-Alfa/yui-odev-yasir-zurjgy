using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PaySync.Api.Common;

/// <summary>Amounts are strings in JSON, so no client rounds them.</summary>
internal static class AmountText
{
    /// <summary>At most 17 digits before the point and 2 after it, like numeric(19,2).</summary>
    public const string Pattern = @"(0|[1-9][0-9]{0,16})(\.[0-9]{1,2})?";

    /// <summary>For text that matches <see cref="Pattern"/>.</summary>
    public static decimal Parse(string amount) =>
        decimal.Parse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    [return: NotNullIfNotNull(nameof(amount))]
    public static string? Format(decimal? amount) => amount?.ToString("F2", CultureInfo.InvariantCulture);
}
