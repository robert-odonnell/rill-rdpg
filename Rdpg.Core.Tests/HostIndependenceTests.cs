using System.Globalization;
using Xunit;

namespace Rdpg.Core.Tests;

// The generated text is a function of the grammar and the names it is
// generated with; the host's culture does not reach it (RDPG-CONTRACT-014).
public sealed class HostIndependenceTests
{
#pragma verifies RDPG-CONTRACT-014(1), RDPG-CONTRACT-014(2)
    [Theory]
    [InlineData("sv-SE")]
    [InlineData("fa-IR")]
    [InlineData("tr-TR")]
    public void TheHostCultureDoesNotChangeTheGeneratedText(string cultureName)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (var (grammar, parser) in GeneratedFixtureFreshnessTests.Fixtures)
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                var invariant = GeneratedFixtureFreshnessTests.Render(grammar, parser);
                CultureInfo.CurrentCulture = new CultureInfo(cultureName);
                var hosted = GeneratedFixtureFreshnessTests.Render(grammar, parser);

                // Every fixture's parser writes negative numbers, which ICU
                // spells with U+2212 in some of these cultures.
                Assert.Contains("return -1;", invariant[0].Text, StringComparison.Ordinal);
                Assert.Equal(invariant, hosted);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
