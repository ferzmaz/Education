using System.Globalization;

namespace Education.Core;

public static class FirstStart
{
    // New data only: Russian where it is commonly read, English for everyone else. Settings can change it at any time.
    public static void ChooseLanguage(Engine engine, CultureInfo system)
    { if (system.TwoLetterISOLanguageName is not ("ru" or "uk" or "be" or "kk")) engine.UpdateSettings(s => s.Language = "en"); }
}
