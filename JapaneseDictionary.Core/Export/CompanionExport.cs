using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

using JapaneseDictionary.Core.Models;
using JapaneseDictionary.Core.Search;

namespace JapaneseDictionary.Core.Export;

public static partial class CompanionExport
{
    public sealed record Row(DictionaryEntry Entry, int? JlptLevel, IReadOnlyList<TranslatedSense> Translations);
    public sealed record Result(byte[] Json, int Exported, int Skipped, bool Truncated);

    public sealed record PracticeEntry(int EntryId, string Form, string Reading, string? GlossesJson,
        int? JlptLevel, string Attribution);

    public const int MaxEntries = 2000;

    private const string DictionaryAttribution =
        "JMdict/EDICT © Electronic Dictionary Research and Development Group, CC BY-SA 4.0 (edrdg.org).";
    private const string JlptAttribution =
        " JLPT levels: Jonathan Waller (tanos.co.uk), CC BY, via stephenmk/yomitan-jlpt-vocab, CC BY-SA 4.0.";

    public static Result Build(IEnumerable<Row> rows, string? listName, Guid requestId)
    {
        var exported = new List<(Row Row, Dictionary<string, string[]> Glosses)>();
        var skipped = 0;
        var truncated = false;
        foreach (var row in rows)
        {
            if (exported.Count == MaxEntries)
            {
                truncated = true;
                break;
            }

            var glosses = BuildGlosses(row);
            if (glosses is null || !IsValidForm(PracticeForm(row.Entry)) || !IsValidForm(row.Entry.PrimaryReading))
            {
                skipped++;
                continue;
            }

            exported.Add((row, glosses));
        }

        listName = listName?.Trim();
        if (string.IsNullOrEmpty(listName)) listName = null;
        else if (listName.Length > 60)
        {
            var length = char.IsHighSurrogate(listName[59]) && char.IsLowSurrogate(listName[60]) ? 59 : 60;
            listName = listName[..length];
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteString("requestId", requestId.ToString("D"));
            writer.WriteString("listName", listName);
            writer.WriteString("attribution", DictionaryAttribution + (exported.Any(e => e.Row.JlptLevel.HasValue) ? JlptAttribution : ""));
            writer.WriteStartArray("entries");
            foreach (var (row, glosses) in exported)
            {
                writer.WriteStartObject();
                writer.WriteString("source", "jmdict");
                writer.WriteNumber("entryId", row.Entry.Id);
                writer.WriteString("form", PracticeForm(row.Entry));
                writer.WriteString("reading", row.Entry.PrimaryReading);
                if (row.JlptLevel is { } level) writer.WriteNumber("jlpt", level);
                writer.WriteStartObject("glosses");
                foreach (var (language, meanings) in glosses)
                {
                    writer.WriteStartArray(language);
                    foreach (var meaning in meanings) writer.WriteStringValue(meaning);
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return new Result(stream.ToArray(), exported.Count, skipped, truncated);
    }

    public static PracticeEntry? BuildPracticeEntry(Row row)
    {
        var form = PracticeForm(row.Entry);
        var reading = row.Entry.PrimaryReading;
        if (row.Entry.Id <= 0 || !IsValidForm(form) || !IsValidForm(reading)) return null;

        var glosses = BuildGlosses(row);
        var glossesJson = glosses is null ? null : JsonSerializer.Serialize(glosses);
        var level = row.JlptLevel is >= 1 and <= 5 ? row.JlptLevel : null;
        return new PracticeEntry(row.Entry.Id, form, reading, glossesJson, level,
            DictionaryAttribution + (level.HasValue ? JlptAttribution : ""));
    }

    private static Dictionary<string, string[]>? BuildGlosses(Row row)
    {
        // Loanwords like ラジオ can have a romanization as their only gloss.
        var english = Meanings(row.Entry.MeaningGlosses);
        if (english.Length == 0) english = Meanings(row.Entry.Senses.SelectMany(s => s.Glosses));
        if (english.Length == 0) return null;

        var glosses = new Dictionary<string, string[]> { ["en"] = english };
        foreach (var language in row.Translations.GroupBy(t => t.Lang))
        {
            var code = TranslationLanguages.Find(language.Key)?.Iso1 ?? language.Key;
            if (code == "en") continue;
            var meanings = Meanings(language.OrderBy(t => t.Order).SelectMany(t => t.Glosses));
            if (meanings.Length > 0) glosses[code] = meanings;
        }
        return glosses;
    }

    private static string[] Meanings(IEnumerable<string> glosses) =>
        RejoinBrackets(glosses).Select(g => GlossNotes.WithoutOrigin(LanguageTag().Replace(g.Trim(), "")))
            .Where(g => g.Length is > 0 and <= 80 && !OnlyBrackets().IsMatch(g)).Take(5).ToArray();

    // 其れでは is the entry's only kanji spelling, but people write それでは. Quizzing an
    // uncommon spelling teaches nothing, so a common reading wins over it here. The
    // word page keeps its headline.
    private static string PracticeForm(DictionaryEntry entry) =>
        !entry.KanjiForms.Any(k => k.IsCommon) && entry.Readings.Any(r => r.IsCommon)
            ? entry.PrimaryReading
            : entry.PrimaryText;

    // The database splits the translated glosses on commas, even inside brackets:
    // "tomarse (tiempo, dinero)" is stored as "tomarse (tiempo" and "dinero)".
    private static IEnumerable<string> RejoinBrackets(IEnumerable<string> glosses)
    {
        string? open = null;
        foreach (var gloss in glosses)
        {
            var text = open == null ? gloss : $"{open}, {gloss.Trim()}";
            if (text.Count(c => c == '(') > text.Count(c => c == ')'))
            {
                open = text;
                continue;
            }
            open = null;
            yield return text;
        }
    }

    [GeneratedRegex(@"^\([a-z]{2,3}\)\s+")]
    private static partial Regex LanguageTag();

    [GeneratedRegex(@"^\([^()]*\)$")]
    private static partial Regex OnlyBrackets();

    private static bool IsValidForm(string text) =>
        text.Length is > 0 and <= 32 && !text.Any(c => c is '<' or '>' || char.IsControl(c));
}
