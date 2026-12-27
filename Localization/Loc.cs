using System;
using System.Collections.Generic;
using System.Globalization;
using Dalamud.Game;
using FCCH.Diagnostics;

namespace FCCH.Localization
{
    internal static class Loc
    {
        internal sealed record Language(string Code, string CultureName, string NativeName, string Tag, string DalamudName, bool GlobalGameFont);

        private static readonly Language English = new("en", "en", "English", "EN", "English", true);

        internal static readonly Language[] Languages =
        [
            English,
            new("zh", "zh-Hans", "简体中文", "简中", "中文 (Simplified)", false),
            new("de", "de", "Deutsch", "DE", "Deutsch", true),
#if DEBUG
            new("qps-ploc", "qps-ploc", "Pseudo", "QPS", "Pseudo", true),
#endif
        ];

        private static readonly HashSet<string> WarnedKeys = new(StringComparer.Ordinal);

        internal static int Version { get; private set; }
        internal static Language Current { get; private set; } = English;
        internal static bool IsAutomatic { get; private set; } = true;
        internal static CultureInfo FormatCulture { get; private set; } = CultureInfo.InvariantCulture;
        internal static CultureInfo GameCulture { get; private set; } = CultureInfo.InvariantCulture;
        internal static CultureInfo GameFormatCulture { get; private set; } = CultureInfo.InvariantCulture;

        internal static Language AutomaticLanguage => Find(Plugin.PluginInterface.UiLanguage) ?? English;

        internal static void Apply()
        {
            var chosen = Find(Plugin.Configuration.Language);
            IsAutomatic = chosen == null;
            Current = chosen ?? AutomaticLanguage;
            var culture = CultureInfo.GetCultureInfo(Current.CultureName);
            Strings.Culture = culture;
            FormatCulture = NumberCulture(culture);
            GameCulture = Current.GlobalGameFont || !IsGlobalClient() ? culture : CultureInfo.GetCultureInfo(English.CultureName);
            GameFormatCulture = NumberCulture(GameCulture);
            Version++;
            Log.Info($"[Loc] Language: {Current.CultureName} ({(IsAutomatic ? "Automatic" : "chosen")})");
            if (!Equals(GameCulture, culture))
                Log.Info($"[Loc] Chat and right-click text: {GameCulture.Name} (the game font has no {Current.CultureName} glyphs)");
        }

        private static bool IsGlobalClient()
            => Plugin.ClientState.ClientLanguage is ClientLanguage.Japanese or ClientLanguage.English or ClientLanguage.German or ClientLanguage.French;

        internal static string Text(string name) => Strings.ResourceManager.GetString(name, Strings.Culture)!;

        internal static string GameText(string name) => Strings.ResourceManager.GetString(name, GameCulture)!;

        internal static string Format(string name, params object[] args) => FormatIn(Strings.Culture, FormatCulture, name, args);

        internal static string GameFormat(string name, params object[] args) => FormatIn(GameCulture, GameFormatCulture, name, args);

        private static string FormatIn(CultureInfo? culture, CultureInfo numbers, string name, object[] args)
        {
            var pattern = Strings.ResourceManager.GetString(name, culture)!;
            try
            {
                return string.Format(numbers, pattern, args);
            }
            catch (FormatException)
            {
                if (WarnedKeys.Add(name))
                    Log.Warning($"[Loc] {name} has a broken placeholder in {Current.CultureName}; showing English.");
                return string.Format(numbers, Strings.ResourceManager.GetString(name, CultureInfo.InvariantCulture)!, args);
            }
        }

        private static Language? Find(string? code)
        {
            var canonical = (code ?? string.Empty).Trim().ToLowerInvariant();
            foreach (var language in Languages)
            {
                if (language.Code == canonical) return language;
            }
            return null;
        }

        private static CultureInfo NumberCulture(CultureInfo culture)
        {
            if (culture.NumberFormat.NumberGroupSeparator != " ") return culture;
            var copy = (CultureInfo)culture.Clone();
            copy.NumberFormat.NumberGroupSeparator = " ";
            return copy;
        }

        internal sealed class Cached<T0> where T0 : IEquatable<T0>
        {
            private string _name = string.Empty;
            private T0 _arg = default!;
            private int _version = -1;
            private string _text = string.Empty;

            internal string Get(string name, T0 arg)
            {
                if (_version == Version && _name == name && _arg.Equals(arg)) return _text;
                _name = name;
                _arg = arg;
                _version = Version;
                _text = Format(name, arg);
                return _text;
            }
        }

        internal sealed class Cached<T0, T1> where T0 : IEquatable<T0> where T1 : IEquatable<T1>
        {
            private string _name = string.Empty;
            private T0 _arg0 = default!;
            private T1 _arg1 = default!;
            private int _version = -1;
            private string _text = string.Empty;

            internal string Get(string name, T0 arg0, T1 arg1)
            {
                if (_version == Version && _name == name && _arg0.Equals(arg0) && _arg1.Equals(arg1)) return _text;
                _name = name;
                _arg0 = arg0;
                _arg1 = arg1;
                _version = Version;
                _text = Format(name, arg0, arg1);
                return _text;
            }
        }
    }
}
