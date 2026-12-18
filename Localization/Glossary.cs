#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Game;
using Lumina.Excel;
using Lumina.Excel.Exceptions;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Newtonsoft.Json;
using FCCH.Diagnostics;

namespace FCCH.Localization
{
    internal static class Glossary
    {
        private static readonly HashSet<string> Terms = new(StringComparer.OrdinalIgnoreCase)
        {
            "Company Chest", "Free Company", "Company Workshop", "Gil", "Shard", "Crystal", "Cluster", "Fire", "Ice",
            "Wind", "Earth", "Lightning", "Water", "Materia", "Dye", "Medicine", "Meal", "Gardening", "Housing",
            "Equipment", "Materials", "Deposit", "Withdraw", "Item", "Category",
        };

        private static readonly ClientLanguage[] Translations = { ClientLanguage.Japanese, ClientLanguage.German, ClientLanguage.French };

        private const uint ChestObjectRow = 2000470;
        private const uint ChestFurnishingItemRow = 6559;

        private sealed record Entry(string Term, string Sheet, uint Row, string English, Dictionary<string, string> Translated);

        private sealed record Output(List<Entry> Entries, List<string> NotFound);

        internal static string Write()
        {
            var entries = new List<Entry>();
            Collect<Item>(nameof(Item), row => row.Name, entries, ChestFurnishingItemRow);
            Collect<ItemUICategory>(nameof(ItemUICategory), row => row.Name, entries, null);
            Collect<EObjName>(nameof(EObjName), row => row.Singular, entries, ChestObjectRow);
            Collect<Addon>(nameof(Addon), row => row.Text, entries, null);

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
                found.Add(entry.Term);
            var notFound = new List<string>();
            foreach (var term in Terms)
            {
                if (!found.Contains(term))
                    notFound.Add(term);
            }

            var path = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "glossary.json");
            try
            {
                File.WriteAllText(path, JsonConvert.SerializeObject(new Output(entries, notFound), Formatting.Indented));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning($"[Glossary] Could not write {path}: {ex.Message}");
                return $"Glossary not written: {ex.Message}";
            }

            Log.Info($"[Glossary] {entries.Count} entries written to {path}");
            return $"Glossary: {entries.Count} entries written to {path}";
        }

        private static void Collect<T>(string sheet, Func<T, ReadOnlySeString> text, List<Entry> entries, uint? extraRow)
            where T : struct, IExcelRow<T>
        {
            ExcelSheet<T> english;
            try
            {
                english = Plugin.Data.GetExcelSheet<T>(ClientLanguage.English);
            }
            catch (UnsupportedLanguageException)
            {
                Log.Warning($"[Glossary] {sheet} has no English text on this client; skipped.");
                return;
            }

            var translatedSheets = new Dictionary<string, ExcelSheet<T>>();
            foreach (var language in Translations)
            {
                try
                {
                    translatedSheets[language.ToString()] = Plugin.Data.GetExcelSheet<T>(language);
                }
                catch (UnsupportedLanguageException)
                {
                    Log.Warning($"[Glossary] {sheet} has no {language} text on this client; skipped.");
                }
            }

            foreach (var row in english)
            {
                var value = text(row).ExtractText().Trim();
                bool isTerm = Terms.Contains(value);
                if (!isTerm && row.RowId != extraRow)
                    continue;

                var translated = new Dictionary<string, string>();
                foreach (var (language, translatedSheet) in translatedSheets)
                {
                    var match = translatedSheet.GetRowOrDefault(row.RowId);
                    if (match.HasValue)
                        translated[language] = text(match.Value).ExtractText();
                }

                entries.Add(new Entry(isTerm ? value : "(chest)", sheet, row.RowId, value, translated));
            }
        }
    }
}
#endif
