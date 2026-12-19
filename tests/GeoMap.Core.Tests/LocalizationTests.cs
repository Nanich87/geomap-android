namespace GeoMap.Core.Tests
{
    using System.Globalization;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Resources;
    using Xunit;

    public class LocalizationTests
    {
        [Fact]
        public void Messages_follow_the_ui_language()
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = new CultureInfo("en-US");
                Assert.Equal("No fix", FixQuality.Invalid.ToDisplayText());
                Assert.Equal("Wrong user name or password.", CoreStrings.WrongUserOrPassword);

                CultureInfo.CurrentUICulture = new CultureInfo("bg-BG");
                Assert.Equal("Няма решение", FixQuality.Invalid.ToDisplayText());

                // A language without its own texts falls back to English.
                CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
                Assert.Equal("No fix", FixQuality.Invalid.ToDisplayText());
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }
    }
}
