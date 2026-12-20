namespace GeoMap.Core.Tests
{
    using System.Globalization;
    using System.Runtime.CompilerServices;

    /// <summary>The tests check the Bulgarian messages, whatever the language of the machine that runs them.</summary>
    internal static class TestCulture
    {
        /// <summary>Sets Bulgarian as the UI language before any test runs.</summary>
        [ModuleInitializer]
        internal static void UseBulgarian()
        {
            CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("bg-BG");
            CultureInfo.CurrentUICulture = new CultureInfo("bg-BG");
        }
    }
}
