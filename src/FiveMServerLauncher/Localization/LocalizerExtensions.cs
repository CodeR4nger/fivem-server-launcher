using System.Globalization;

namespace FiveMServerLauncher.Localization;

public static class LocalizerExtensions
{
    /// <summary>
    /// The culture numbers are written in: the UI language's, not the system's (an English UI
    /// on a Spanish system reads "33.3 GB", not "33,3 GB").
    /// </summary>
    public static CultureInfo Culture(this ILocalizer localizer)
    {
        try
        {
            return CultureInfo.GetCultureInfo(localizer.Language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }
}
