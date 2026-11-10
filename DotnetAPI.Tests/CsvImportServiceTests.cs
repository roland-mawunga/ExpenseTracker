using System.Text;
using CsvHelper;
using DotnetAPI.Models;
using DotnetAPI.Repositories;
using DotnetAPI.Services;

namespace DotnetAPI.Tests;

/// <summary>
/// Baseline tests that pin down the CURRENT behaviour of CsvImportService.
/// Several of these document known-questionable behaviour (marked "CURRENT BEHAVIOUR")
/// so that intentional changes later show up as deliberate test updates.
/// </summary>
public class CsvImportServiceTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly CsvImportService _service;

    public CsvImportServiceTests()
    {
        _service = new CsvImportService(new CategoryRepository(_db.Settings));
    }

    public void Dispose() => _db.Dispose();

    private List<Transaction> Import(params (string Date, string Description, string Amount)[] rows)
    {
        var sb = new StringBuilder("Date,Description,Amount\n");
        foreach (var (date, description, amount) in rows)
            sb.Append($"{date},{description},\"{amount}\"\n");

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(sb.ToString()));
        return _service.ParseAndCategorize(stream).ToList();
    }

    private Transaction ImportOne(string date = "2024-01-15", string description = "TEST", string amount = "-1.00")
        => Assert.Single(Import((date, description, amount)));

    // ---------- Dates ----------

    [Theory]
    [InlineData("2024-01-15")]   // yyyy-MM-dd
    [InlineData("15/01/2024")]   // dd/MM/yyyy
    [InlineData("01/15/2024")]   // MM/dd/yyyy (only because dd/MM fails for month 15)
    [InlineData("15-01-2024")]   // dd-MM-yyyy
    [InlineData("20240115")]     // yyyyMMdd
    public void ParsesSupportedDateFormats(string input)
    {
        Assert.Equal(new DateTime(2024, 1, 15), ImportOne(date: input).Date);
    }

    [Fact]
    public void AmbiguousSlashDate_IsReadAsDayFirst()
    {
        Assert.Equal(new DateTime(2026, 4, 3), ImportOne(date: "03/04/2026").Date);
    }

    [Theory]
    [InlineData("1/4/2026")]      // single-digit day/month
    [InlineData("15 Jan 2024")]   // month name
    [InlineData("2024-01-15 10:30:00")] // with time
    [InlineData("not a date")]
    public void UnparseableDate_FallsBackToNow_CURRENT_BEHAVIOUR(string input)
    {
        var before = DateTime.UtcNow;
        var date = ImportOne(date: input).Date;
        var after = DateTime.UtcNow;

        Assert.InRange(date, before, after);
    }

    // ---------- Amounts ----------

    [Theory]
    [InlineData("-842.65", 842.65, "debit")]
    [InlineData("28500.0", 28500.0, "credit")]
    [InlineData("R 1 234.56", 1234.56, "credit")]
    [InlineData("-$500.00", 500.00, "debit")]
    [InlineData("-1,234.56", 1234.56, "debit")]
    [InlineData("500.00-", 500.00, "debit")]   // trailing minus is accepted
    public void ParsesAmountsAndDerivesType(string input, double expectedAmount, string expectedType)
    {
        var t = ImportOne(amount: input);

        Assert.Equal((decimal)expectedAmount, t.Amount);
        Assert.Equal(expectedType, t.Type);
    }

    [Fact]
    public void BracketedNegative_IsTreatedAsCredit_CURRENT_BEHAVIOUR()
    {
        var t = ImportOne(amount: "(500.00)");

        Assert.Equal(500.00m, t.Amount);
        Assert.Equal("credit", t.Type);
    }

    [Fact]
    public void CommaDecimalFormat_IsMisparsed_CURRENT_BEHAVIOUR()
    {
        // "1.234,56" -> comma stripped -> "1.23456"
        Assert.Equal(1.23456m, ImportOne(amount: "1.234,56").Amount);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    public void UnparseableAmount_BecomesZeroCredit_CURRENT_BEHAVIOUR(string input)
    {
        var t = ImportOne(amount: input);

        Assert.Equal(0m, t.Amount);
        Assert.Equal("credit", t.Type);
    }

    // ---------- Rows, headers, categorisation ----------

    [Fact]
    public void RowsWithEmptyDescription_AreSkipped()
    {
        var result = Import(("2024-01-15", "", "-10.00"), ("2024-01-16", "CHECKERS", "-20.00"));

        Assert.Equal("CHECKERS", Assert.Single(result).Description);
    }

    [Fact]
    public void MissingRequiredHeader_Throws()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("Transaction Date,Description,Amount\n2024-01-15,X,-1\n"));

        Assert.Throws<HeaderValidationException>(() => _service.ParseAndCategorize(stream).ToList());
    }

    [Theory]
    [InlineData("UBER EATS ORDER", "Food & Drink")]
    [InlineData("UBER TRIP CITY", "Transport")]
    [InlineData("checkers hypermarket", "Groceries")]
    [InlineData("SALARY PAYMENT EFT", "Transfers")]   // CURRENT BEHAVIOUR: "payment"/"eft" keywords catch salary
    public void CategorisesByCaseInsensitiveKeyword(string description, string expectedCategory)
    {
        var categories = new CategoryRepository(_db.Settings).GetAll().ToDictionary(c => c.Id, c => c.Name);

        var t = ImportOne(description: description);

        Assert.NotNull(t.CategoryId);
        Assert.Equal(expectedCategory, categories[t.CategoryId!.Value]);
    }

    [Theory]
    [InlineData("Nando's")]        // keyword is "nandos"
    [InlineData("VIDA E CAFFE")]   // keyword is "cafe"
    public void NearMissDescriptions_AreUncategorised_CURRENT_BEHAVIOUR(string description)
    {
        Assert.Null(ImportOne(description: description).CategoryId);
    }
}
