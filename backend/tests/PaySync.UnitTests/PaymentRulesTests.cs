using System.Globalization;
using PaySync.Domain.Payments;

namespace PaySync.UnitTests;

public class PaymentRulesTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("0.01", true)]
    [InlineData("10.500", true)]
    [InlineData("99999999999999999.99", true)]
    [InlineData("0", false)]
    [InlineData("-0.01", false)]
    [InlineData("0.001", false)]
    [InlineData("100000000000000000", false)]
    public void Amount_is_positive_and_fits_the_column(string amount, bool valid)
    {
        Assert.Equal(valid, PaymentRules.IsValidAmount(decimal.Parse(amount, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(TransactionType.Deposit, null, 1, true)]
    [InlineData(TransactionType.Deposit, 1, 2, false)]
    [InlineData(TransactionType.Deposit, null, null, false)]
    [InlineData(TransactionType.Withdrawal, 1, null, true)]
    [InlineData(TransactionType.Withdrawal, 1, 2, false)]
    [InlineData(TransactionType.Withdrawal, null, null, false)]
    [InlineData(TransactionType.Transfer, 1, 2, true)]
    [InlineData(TransactionType.Transfer, 1, 1, false)]
    [InlineData(TransactionType.Transfer, 1, null, false)]
    [InlineData(TransactionType.Transfer, null, 2, false)]
    [InlineData((TransactionType)99, 1, 2, false)]
    public void Accounts_match_the_type(TransactionType type, int? source, int? destination, bool valid)
    {
        Assert.Equal(valid, PaymentRules.AreValidAccounts(type, Id(source), Id(destination)));

        static Guid? Id(int? number) => number is { } value ? new Guid(value, 0, 0, new byte[8]) : null;
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" \t \r\n", null)]
    [InlineData("  rent  for May ", "rent  for May")]
    [InlineData("ö", "ö")]
    public void Description_is_trimmed_and_composed_and_never_empty(string? description, string? expected)
    {
        Assert.True(PaymentRules.TryNormalizeDescription(description, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void Description_length_is_checked_after_normalization()
    {
        const int max = PaymentRules.MaxDescriptionLength;

        Assert.True(PaymentRules.TryNormalizeDescription($" {new string('a', max)} ", out _));
        Assert.True(PaymentRules.TryNormalizeDescription(string.Concat(Enumerable.Repeat("ö", max)), out _));
        Assert.False(PaymentRules.TryNormalizeDescription(new string('a', max + 1), out _));
        // NFC turns U+0958 into two characters.
        Assert.False(PaymentRules.TryNormalizeDescription(new string('क़', max), out _));
    }

    [Fact]
    public void Description_with_a_lone_surrogate_is_rejected()
    {
        Assert.False(PaymentRules.TryNormalizeDescription("a" + (char)0xD800, out _));
        Assert.False(PaymentRules.TryNormalizeDescription((char)0xDC00 + "a", out _));
    }

    [Fact]
    public void Transaction_is_completed_once()
    {
        var succeeded = NewTransaction();
        Assert.Equal(TransactionStatus.Pending, succeeded.Status);
        succeeded.Succeed(s_now);
        Assert.Equal(
            (TransactionStatus.Succeeded, null, s_now),
            (succeeded.Status, succeeded.ErrorCode, succeeded.CompletedAt));

        var failed = NewTransaction();
        Assert.Throws<ArgumentException>(() => failed.Fail(" ", s_now));
        failed.Fail("SOME_ERROR", s_now);
        Assert.Equal(
            (TransactionStatus.Failed, "SOME_ERROR", s_now), (failed.Status, failed.ErrorCode, failed.CompletedAt));

        foreach (var transaction in new[] { succeeded, failed })
        {
            var status = transaction.Status;
            Assert.Throws<InvalidOperationException>(() => transaction.Succeed(s_now));
            Assert.Throws<InvalidOperationException>(() => transaction.Fail("OTHER", s_now));
            Assert.Equal(status, transaction.Status);
        }
    }

    [Fact]
    public void Authorization_is_consumed_once_and_before_it_expires()
    {
        var authorization = NewAuthorization();
        Assert.Throws<InvalidOperationException>(() => authorization.Consume(authorization.ExpiresAt));
        Assert.Null(authorization.ConsumedAt);

        authorization.Consume(s_now);

        Assert.Throws<InvalidOperationException>(() => authorization.Consume(s_now.AddSeconds(1)));
        Assert.Equal(s_now, authorization.ConsumedAt);
    }

    private static Transaction NewTransaction() => new()
    {
        Id = Guid.NewGuid(),
        ReferenceNumber = "TRX-20261201-000000000001",
        Type = TransactionType.Deposit,
        InitiatedByUserId = Guid.NewGuid(),
        IdempotencyKey = "key",
        RequestHash = new byte[32],
        DestinationAccountId = Guid.NewGuid(),
        Amount = 10m,
        Currency = "TRY",
        CreatedAt = s_now,
    };

    private static PaymentAuthorization NewAuthorization() => new()
    {
        Id = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        Type = TransactionType.Withdrawal,
        SourceAccountId = Guid.NewGuid(),
        Amount = 10m,
        Currency = "TRY",
        DetailsHash = new byte[32],
        CreatedAt = s_now,
        ExpiresAt = s_now.AddMinutes(5),
    };
}
