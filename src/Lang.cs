using System.Globalization;

namespace CrystalUI
{
    // English and Portuguese. "auto" follows the Windows display language.
    internal static class Lang
    {
        public static bool Pt { get; private set; }
        public static CultureInfo Culture { get; private set; }

        static string current;

        public static void Use(string setting)
        {
            if (setting == current && Culture != null) return;
            current = setting;
            if (setting == "pt") Pt = true;
            else if (setting == "en") Pt = false;
            else Pt = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt";

            // dates in the menu: the user's regional format if it matches, otherwise a sane default
            var c = CultureInfo.CurrentCulture;
            bool match = c.TwoLetterISOLanguageName == (Pt ? "pt" : "en");
            Culture = match ? c : CultureInfo.GetCultureInfo(Pt ? "pt-BR" : "en-US");
        }

        public static string T(string pt, string en) { return Pt ? pt : en; }
    }
}
