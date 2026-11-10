using DotnetAPI.Models;
using DotnetAPI.Repositories;

namespace DotnetAPI.Tests;

public class DbValueConverterTests
{
    [Theory]
    [InlineData("0.1", 10L)]
    [InlineData("19.99", 1999L)]
    [InlineData("12345.67", 1234567L)]
    [InlineData("0", 0L)]
    [InlineData("0.01", 1L)]
    [InlineData("-842.65", -84265L)]
    [InlineData("99999999999.99", 9999999999999L)]
    public void ToCents_AndBack_IsExact(string amountText, long expectedCents)
    {
        var amount = decimal.Parse(amountText, System.Globalization.CultureInfo.InvariantCulture);

        var cents = DbValueConverter.ToCents(amount);

        Assert.Equal(expectedCents, cents);
        Assert.Equal(amount, DbValueConverter.FromCents(cents));
    }

    [Theory]
    [InlineData("1.005", 101L)]     // half rounds away from zero
    [InlineData("1.004", 100L)]
    [InlineData("-1.005", -101L)]
    [InlineData("1.23456", 123L)]
    public void ToCents_RoundsSubCentValuesHalfAwayFromZero(string amountText, long expectedCents)
    {
        var amount = decimal.Parse(amountText, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expectedCents, DbValueConverter.ToCents(amount));
    }

    [Fact]
    public void ToCents_ThrowsOnOverflowInsteadOfWrapping()
    {
        Assert.Throws<OverflowException>(() => DbValueConverter.ToCents(decimal.MaxValue));
    }

    [Theory]
    [InlineData("0.1")]
    [InlineData("19.99")]
    [InlineData("12345.67")]
    public void Amount_RoundTripsExactlyThroughRepository(string amountText)
    {
        var amount = decimal.Parse(amountText, System.Globalization.CultureInfo.InvariantCulture);
        using var db = new TestDatabase();
        var repo = new TransactionRepository(db.Settings);

        repo.BulkInsert([new Transaction { Date = new DateTime(2024, 1, 1), Description = "X", Amount = amount, Type = "debit", ImportedAt = DateTime.UtcNow }]);

        Assert.Equal(amount, Assert.Single(repo.GetAll()).Amount);
    }

    [Fact]
    public void Timestamps_RoundTripAsUtc()
    {
        var utc = new DateTime(2026, 11, 10, 18, 30, 5, 123, DateTimeKind.Utc);

        var stored = DbValueConverter.ToDbUtcTimestamp(utc);
        var back = DbValueConverter.FromDbUtcTimestamp(stored);

        Assert.Equal("2026-11-10T18:30:05.123Z", stored);
        Assert.Equal(utc, back);
        Assert.Equal(DateTimeKind.Utc, back.Kind);
    }
}
