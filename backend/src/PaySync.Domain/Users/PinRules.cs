namespace PaySync.Domain.Users;

public static class PinRules
{
    public const int Length = 6;

    /// <summary>Six digits, but not one repeated digit or a run such as 123456 or 654321.</summary>
    public static bool IsAllowed(string pin)
    {
        if (pin.Length != Length || !pin.All(char.IsAsciiDigit))
        {
            return false;
        }

        var step = pin[1] - pin[0];
        return step is < -1 or > 1 || pin.Zip(pin.Skip(1)).Any(pair => pair.Second - pair.First != step);
    }
}
