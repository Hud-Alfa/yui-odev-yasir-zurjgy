using PaySync.Domain.Common;

namespace PaySync.UnitTests;

public class MoneyTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("10.5")]
    [InlineData("10.50")]
    [InlineData("10.500")]
    [InlineData("-10.50")]
    [InlineData("0.01")]
    [InlineData("99999999999999999.99")]
    [InlineData("-99999999999999999.99")]
    public void From_accepts_values_with_at_most_two_significant_decimals(string value)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(amount, Money.From(amount).Amount);
    }

    [Theory]
    [InlineData("10.005")]
    [InlineData("0.001")]
    [InlineData("10.501")]
    [InlineData("-10.005")]
    [InlineData("99999999999999999.999")]
    public void From_rejects_more_than_two_decimals(string value)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Throws<ArgumentOutOfRangeException>(() => Money.From(amount));
    }

    [Theory]
    [InlineData("100000000000000000.00")]
    [InlineData("-100000000000000000.00")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("-79228162514264337593543950335")]
    public void From_rejects_values_outside_numeric_19_2(string value)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Throws<ArgumentOutOfRangeException>(() => Money.From(amount));
    }

    [Fact]
    public void Equality_compares_numeric_value_not_scale()
    {
        var a = Money.From(10.5m);
        var b = Money.From(10.500m);

        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, Money.From(10.51m));
    }

    [Fact]
    public void Default_is_zero_and_equals_explicit_zero()
    {
        Money money = default;

        Assert.Equal(0m, money.Amount);
        Assert.Equal(Money.From(0m), money);
    }
}
