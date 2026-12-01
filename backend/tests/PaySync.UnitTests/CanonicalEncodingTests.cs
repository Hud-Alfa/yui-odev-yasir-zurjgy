using PaySync.Domain.Common;

namespace PaySync.UnitTests;

public class CanonicalEncodingTests
{
    // Burada bir değişiklik saklı her PIN ve kod hash'ini işe yaramaz yapar.
    [Fact]
    public void Encoding_never_changes()
    {
        var id = CanonicalEncoding.Format(new Guid("019ACF00-0000-7000-8000-0000000000F1"));

        Assert.Equal("019acf00-0000-7000-8000-0000000000f1", id);
        Assert.Equal(
            "00000006" + "70696E2D7631" + "00000000" + "00000002" + "C3A7",
            Convert.ToHexString(CanonicalEncoding.Encode("pin-v1", "", "\u00E7")));
    }

    [Fact]
    public void Null_differs_from_an_empty_field() =>
        Assert.Equal(
            "FFFFFFFF" + "00000000" + "00000001" + "61",
            Convert.ToHexString(CanonicalEncoding.Encode(null, "", "a")));

    [Fact]
    public void Moving_a_character_to_the_next_field_changes_the_result() =>
        Assert.NotEqual(CanonicalEncoding.Encode("ab", "c"), CanonicalEncoding.Encode("a", "bc"));
}
