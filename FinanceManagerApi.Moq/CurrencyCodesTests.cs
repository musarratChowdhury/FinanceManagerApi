using FinanceManagerApi.Services;

namespace FinanceManagerApi.Moq;

public class CurrencyCodesTests
{
    [Theory]
    [InlineData("BDT", "BDT")]
    [InlineData("bdt", "BDT")]
    [InlineData("Bdt", "BDT")]
    [InlineData("  USD  ", "USD")]
    [InlineData("\"EUR\"", "EUR")]
    public void TryNormalize_AcceptsAThreeLetterCode_AndCanonicalisesIt(string input, string expected)
    {
        Assert.True(CurrencyCodes.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("BD")]
    [InlineData("BDTT")]
    [InlineData("BD1")]
    [InlineData("BD T")]
    [InlineData("৳")]
    [InlineData("US$")]
    public void TryNormalize_RejectsAnythingThatIsNotThreeLetters(string? input)
    {
        Assert.False(CurrencyCodes.TryNormalize(input, out var normalized));
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void Default_IsTheTaka() => Assert.Equal("BDT", CurrencyCodes.Default);
}
