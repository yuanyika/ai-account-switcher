using System;
using System.Globalization;

internal enum UiLanguage
{
    Auto,
    English,
    Chinese
}

internal static class I18n
{
    private static UiLanguage preference = UiLanguage.Auto;
    private static bool isChinese = DetectSystemChinese();

    public static UiLanguage Preference
    {
        get { return preference; }
    }

    public static bool IsChinese
    {
        get { return isChinese; }
    }

    public static void SetLanguage(UiLanguage lang)
    {
        preference = lang;
        if (lang == UiLanguage.English) isChinese = false;
        else if (lang == UiLanguage.Chinese) isChinese = true;
        else isChinese = DetectSystemChinese();
    }

    public static void SetLanguage(string raw)
    {
        SetLanguage(ParseLanguage(raw));
    }

    public static UiLanguage ParseLanguage(string raw)
    {
        string norm = (raw ?? "").Trim().ToLowerInvariant();
        if (norm == "en" || norm == "en-us" || norm == "english") return UiLanguage.English;
        if (norm == "zh" || norm == "zh-cn" || norm == "chinese") return UiLanguage.Chinese;
        return UiLanguage.Auto;
    }

    public static string ToConfigValue(UiLanguage lang)
    {
        if (lang == UiLanguage.English) return "en";
        if (lang == UiLanguage.Chinese) return "zh";
        return "auto";
    }

    public static string T(string en, string zh)
    {
        return isChinese ? zh : en;
    }

    public static string F(string enFormat, string zhFormat, params object[] args)
    {
        return String.Format(CultureInfo.InvariantCulture, isChinese ? zhFormat : enFormat, args);
    }

    private static bool DetectSystemChinese()
    {
        try
        {
            string name = CultureInfo.CurrentUICulture.Name ?? "";
            return name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
