using System.Globalization;
using System.Text;
using PaySync.Domain.Payments;

namespace PaySync.UnitTests;

public class PaymentHashTests
{
    private const string TransferHash = "0B9AB697CA55181175CE9EA7D86D1D0428DDCFE2C1084E9159FD6901D768F7F7";
    private const string UnicodeHash = "43B51DEF0EDBB09C6F5161907A7C6A46997CEB42FB8EF90E903403A5A96347FB";

    private static readonly Guid s_user = new("019ACF00-0000-7000-8000-0000000000F1");
    private static readonly Guid s_source = new("019ACF00-0000-7000-8000-0000000000A1");
    private static readonly Guid s_destination = new("019ACF00-0000-7000-8000-0000000000B1");

    // The expected values come from Python (hashlib and struct), not from this code. A change
    // here would make every stored hash invalid.
    [Theory]
    [InlineData(TransactionType.Transfer, "10.00", null, TransferHash)]
    [InlineData(
        TransactionType.Transfer, "10.00", "",
        "E488A24DDD875DC0C7840E51BE3DE6F10F754D2D61F91AB5AF6A4AA0F95A2818")]
    [InlineData(TransactionType.Transfer, "10.00", "Kira ödemesi ğ \U0001F600", UnicodeHash)]
    [InlineData(
        TransactionType.Deposit, "0.01", null,
        "672D357BFF96E5834899885E8715A10BC9A0269A25D920BE2021168AAD45B529")]
    [InlineData(
        TransactionType.Withdrawal, "99999999999999999.99", null,
        "24C481560C24C01EEFAC3BA5E7DA413885483D87E46337BB4A9A88DB080BD9EC")]
    public void Hash_never_changes(TransactionType type, string amount, string? description, string expected)
    {
        Assert.Equal(expected, Hash(amount, description, type));
    }

    [Theory]
    [InlineData("10")]
    [InlineData("10.0")]
    [InlineData("10.000")]
    public void Equal_amounts_have_the_same_hash_in_every_culture(string amount)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            // Makes sure that this culture would change the result.
            Assert.Equal("10,00", 10m.ToString("F2", CultureInfo.CurrentCulture));

            Assert.Equal(TransferHash, Hash(amount, null));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Extra_decimals_are_rejected_instead_of_rounded() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Hash("10.001", null));

    [Fact]
    public void Composed_and_decomposed_descriptions_have_the_same_hash_after_normalization()
    {
        const string decomposed = " Kira ödemesi ğ \U0001F600 ";
        Assert.NotEqual(UnicodeHash, Hash("10.00", decomposed.Trim()));

        Assert.True(PaymentRules.TryNormalizeDescription(decomposed, out var normalized));
        Assert.Equal(UnicodeHash, Hash("10.00", normalized));
    }

    [Fact]
    public void Description_with_a_lone_surrogate_has_no_hash()
    {
        Assert.Throws<EncoderFallbackException>(() => Hash("10.00", "a" + (char)0xD800));
        Assert.Throws<EncoderFallbackException>(() => Hash("10.00", (char)0xDC00 + "a"));
    }

    private static string Hash(
        string amount, string? description, TransactionType type = TransactionType.Transfer) =>
        Convert.ToHexString(PaymentHash.Compute(
            type,
            s_user,
            type == TransactionType.Deposit ? null : s_source,
            type switch
            {
                TransactionType.Deposit => s_source,
                TransactionType.Transfer => s_destination,
                _ => null,
            },
            decimal.Parse(amount, CultureInfo.InvariantCulture),
            "TRY",
            description));
}
