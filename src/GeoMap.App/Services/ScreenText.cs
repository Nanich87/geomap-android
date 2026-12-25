namespace GeoMap.App.Services
{
    /// <summary>The phone's text size, for layouts that must fit numbers on a narrow screen or with large text.</summary>
    public static class ScreenText
    {
        /// <summary>How many times larger than normal the text is, from the phone's settings.</summary>
        public static double Scale => Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1;
    }
}
