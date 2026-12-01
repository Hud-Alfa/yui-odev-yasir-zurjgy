using PaySync.Domain.Users;

namespace PaySync.UnitTests;

public class PinRulesTests
{
    [Theory]
    [InlineData("482915", true)]
    [InlineData("112233", true)]
    [InlineData("123455", true)]
    [InlineData("024680", true)]
    [InlineData("000000", false)]
    [InlineData("123456", false)]
    [InlineData("987654", false)]
    [InlineData("48291", false)]
    [InlineData("4829150", false)]
    [InlineData("48291a", false)]
    // Arabic-Indic digits.
    [InlineData("\u0664\u0668\u0662\u0669\u0661\u0665", false)]
    public void Only_six_digits_without_a_simple_pattern_are_allowed(string pin, bool allowed) =>
        Assert.Equal(allowed, PinRules.IsAllowed(pin));
}
