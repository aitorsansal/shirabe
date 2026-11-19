using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using JapaneseDictionary.Core.Data;
using JapaneseDictionary.Core.Export;
using JapaneseDictionary.Core.Models;
using JapaneseDictionary.Core.Search;
using JapaneseDictionary.Resources.Localization;
using JapaneseDictionary.Services;
using JapaneseDictionary.Views;

namespace JapaneseDictionary.ViewModels;

[QueryProperty(nameof(EntryId), "entryId")]
public partial class WordDetailViewModel : ObservableObject
{
    private const int CompoundsLimit = 8;
    private const int ExamplesLimit = 20;

    private readonly AppDataContext data;
    private readonly JapaneseTtsService tts;

    public WordDetailViewModel(AppDataContext data, JapaneseTtsService tts)
    {
        this.data = data;
        this.tts = tts;
    }

    [ObservableProperty]
    private bool isFavorite;

    [ObservableProperty]
    private bool canSpeak;

    [ObservableProperty]
    private bool canPractise;

    [ObservableProperty]
    private int entryId;

    [ObservableProperty]
    private string entryWord = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EntryRomaji))]
    private string entryReading = "";

    public string EntryRomaji => RomajiConverter.ToRomaji(EntryReading);

    /// <summary>Downstep positions of the headword's reading (first is the main one);
    /// empty when Kanjium has none, in which case the plain reading label shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPitch), nameof(HasNoPitch))]
    private IReadOnlyList<int> pitchAccents = [];

    public bool HasPitch => PitchAccents.Count > 0;
    public bool HasNoPitch => !HasPitch;

    [ObservableProperty]
    private DetailTab selectedTab = DetailTab.Meaning;

    [ObservableProperty]
    private bool showConjugationTab;

    public ObservableCollection<EntryBadge> Badges { get; } = [];
    public ObservableCollection<SenseGroup> SenseGroups { get; } = [];
    public ObservableCollection<TranslatedBlock> TranslatedBlocks { get; } = [];
    public ObservableCollection<FormChip> OtherForms { get; } = [];
    public ObservableCollection<CompoundRow> Compounds { get; } = [];
    public ObservableCollection<ExampleCard> Examples { get; } = [];
    public ObservableCollection<KanjiCard> KanjiCards { get; } = [];
    public ObservableCollection<ConjugationTableRow> ConjugationRows { get; } = [];

    public bool HasOtherForms => OtherForms.Count > 0;

    public bool HasCompounds => Compounds.Count > 0;
    public string ConjugationNote { get; private set; } = "";

    public bool IsMeaningTab => SelectedTab == DetailTab.Meaning;
    public bool IsSentencesTab => SelectedTab == DetailTab.Sentences;
    public bool IsKanjiTab => SelectedTab == DetailTab.Kanji;
    public bool IsConjugationTab => SelectedTab == DetailTab.Conjugation;

    // The Meaning tab is built on open; the others only the first time they're
    // selected, so opening a word doesn't lay out three hidden tabs.
    private DictionaryEntry? loadedEntry;
    private IReadOnlyList<ConjugationTableRow> conjugationTable = [];
    private bool examplesLoaded;
    private bool kanjiLoaded;
    private bool conjugationLoaded;

    private sealed record MeaningContent(
        DictionaryEntry Entry,
        IReadOnlyList<int> PitchAccents,
        List<EntryBadge> Badges,
        List<SenseGroup> SenseGroups,
        List<TranslatedBlock> TranslatedBlocks,
        List<FormChip> OtherForms,
        List<CompoundRow> Compounds,
        IReadOnlyList<ConjugationTableRow> ConjugationTable,
        string ConjugationNote);

    partial void OnEntryIdChanged(int value) => _ = LoadAsync();

    // Concurrent so the tab buttons don't disable themselves while a tab loads.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SelectTab(string tabName)
    {
        CancelAutoplay();
        SelectedTab = Enum.Parse<DetailTab>(tabName);
        OnPropertyChanged(nameof(IsMeaningTab));
        OnPropertyChanged(nameof(IsSentencesTab));
        OnPropertyChanged(nameof(IsKanjiTab));
        OnPropertyChanged(nameof(IsConjugationTab));

        await LoadTabContentAsync(SelectedTab);
    }

    [RelayCommand]
    private async Task OpenCompoundAsync(CompoundRow compound)
    {
        if (compound.EntryId is { } id)
        {
            data.UserDataRepository.RecordView(id);
            await Shell.Current.GoToAsync($"{nameof(WordDetailPage)}?entryId={id}");
        }
        // No linked entry id (a compound outside the dictionary we resolved,
        // e.g. found only by kanji overlap with no exact match) — nothing to
        // navigate to; the row simply isn't tappable in that case (see XAML).
    }

    [RelayCommand]
    private static Task OpenKanjiWordsAsync(string character) =>
        Shell.Current.GoToAsync($"{nameof(KanjiWordsPage)}?kanji={Uri.EscapeDataString(character)}");

    [RelayCommand]
    private static Task CopyTextAsync(string? text) => ClipboardCopy.CopyAsync(text);

    [RelayCommand]
    private void StepStroke(KanjiCard card)
    {
        // A manual tap takes over from the autoplay and continues from the current stroke.
        CancelAutoplay();
        card.Step();
    }

    private CancellationTokenSource? autoplayCts;

    private void CancelAutoplay()
    {
        autoplayCts?.Cancel();
        autoplayCts?.Dispose();
        autoplayCts = null;
    }

    private async Task AutoplayAsync(KanjiCard card)
    {
        CancelAutoplay();
        var cts = autoplayCts = new CancellationTokenSource();
        try { await card.PlayAsync(cts.Token); }
        catch (OperationCanceledException) { }
    }

    // The kana reading, not the headword: TTS engines misread kanji often
    // enough (rare readings, jukujikun) that the reading is the safer input.
    [RelayCommand]
    private Task SpeakWordAsync() => tts.SpeakAsync(EntryReading);

    [RelayCommand]
    private Task SpeakSentenceAsync(ExampleCard example) => tts.SpeakAsync(example.Japanese);

    [RelayCommand]
    private void ToggleFavorite()
    {
        if (loadedEntry == null) return;
        if (IsFavorite) data.UserDataRepository.RemoveFavorite(EntryId);
        else data.UserDataRepository.AddFavorite(EntryId);
        IsFavorite = !IsFavorite;
    }

    [RelayCommand]
    private async Task OpenAddToListAsync()
    {
        if (loadedEntry == null) return;
        var sheet = App.Services.GetRequiredService<AddToListSheetPage>();
        await sheet.LoadAsync(EntryId, EntryWord);
        sheet.Closed = () => IsFavorite = data.UserDataRepository.IsFavorite(EntryId);
        await Shell.Current.Navigation.PushModalAsync(sheet);
    }

    [RelayCommand]
    private async Task PractiseAsync()
    {
        if (loadedEntry is not { } entry || entry.Id != EntryId) return;

        var status = PracticeApp.GetEntryStatus();
        if (status != PracticeAppStatus.Ok)
        {
            await PracticeApp.ShowAvailabilityPromptAsync(status, singleEntry: true);
            return;
        }

        var repository = data.DictionaryRepository;
        var languages = TranslationPreferences.Selected;
        var payload = await Task.Run(() => CompanionExport.BuildPracticeEntry(new CompanionExport.Row(entry,
            repository.GetJlptLevel(entry.Id), repository.GetTranslatedSenses(entry.Id, languages))));

        if (payload == null)
        {
            await Shell.Current.DisplayAlertAsync(AppResources.Word_PractiseInNnp,
                AppResources.Word_PractiseUnavailable, AppResources.Common_Done);
            return;
        }

        status = PracticeApp.OpenEntry(payload);
        if (status != PracticeAppStatus.Ok) await PracticeApp.ShowAvailabilityPromptAsync(status, singleEntry: true);
    }

    public void OnDisappearing()
    {
        CancelAutoplay();
        tts.Stop();
    }

    [RelayCommand]
    private static async Task GoBackAsync() => await Shell.Current.GoToAsync("..");

    private async Task LoadAsync()
    {
        await data.EnsureInitializedAsync();

        var entryId = EntryId;
        var content = await Task.Run(() => BuildMeaningContent(entryId));
        if (content is null) return;

        if (entryId != EntryId) return;
        loadedEntry = content.Entry;
        CanPractise = true;
        EntryWord = content.Entry.PrimaryText;
        EntryReading = content.Entry.PrimaryReading;
        PitchAccents = content.PitchAccents;
        IsFavorite = data.UserDataRepository.IsFavorite(entryId);
        CanSpeak = await tts.IsAvailableAsync();
        Fill(Badges, content.Badges);
        Fill(SenseGroups, content.SenseGroups);
        Fill(TranslatedBlocks, content.TranslatedBlocks);
        Fill(OtherForms, content.OtherForms);
        OnPropertyChanged(nameof(HasOtherForms));
        Fill(Compounds, content.Compounds);
        OnPropertyChanged(nameof(HasCompounds));

        conjugationTable = content.ConjugationTable;
        ShowConjugationTab = conjugationTable.Count > 0;
        ConjugationNote = content.ConjugationNote;
        OnPropertyChanged(nameof(ConjugationNote));

        if (SelectedTab != DetailTab.Meaning)
            await LoadTabContentAsync(SelectedTab);
    }

    private async Task LoadTabContentAsync(DetailTab tab)
    {
        if (loadedEntry is not { } entry) return;

        switch (tab)
        {
            case DetailTab.Sentences when !examplesLoaded:
                examplesLoaded = true;
                Fill(Examples, await Task.Run(() => BuildExamples(entry)));
                break;
            case DetailTab.Kanji when !kanjiLoaded:
                kanjiLoaded = true;
                Fill(KanjiCards, await Task.Run(() => BuildKanjiCards(entry)));
                if (KanjiCards.Count > 0 && SelectedTab == DetailTab.Kanji
                    && KanjiCards[0].TotalStrokes > 0 && MotionSettings.AnimationsEnabled)
                    _ = AutoplayAsync(KanjiCards[0]);
                break;
            case DetailTab.Conjugation when !conjugationLoaded:
                conjugationLoaded = true;
                Fill(ConjugationRows, conjugationTable);
                break;
        }
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items) target.Add(item);
    }

    private MeaningContent? BuildMeaningContent(int entryId)
    {
        var entry = data.DictionaryRepository.GetEntry(entryId);
        if (entry == null) return null;

        var wordClasses = data.DictionaryRepository.GetEntryWordClasses(entryId);
        var primaryClass = wordClasses.FirstOrDefault();
        var conjugationTable = BuildConjugationTable(entry, primaryClass);

        var pitch = data.DictionaryRepository.GetPitchAccents(entryId)
            .FirstOrDefault(p => p.Reading == entry.PrimaryReading)?.Accents ?? [];

        return new MeaningContent(
            entry,
            pitch,
            BuildBadges(entry, wordClasses, data.DictionaryRepository.GetJlptLevel(entryId)),
            BuildSenseGroups(entry),
            BuildTranslatedBlocks(entry),
            BuildOtherForms(entry),
            BuildCompounds(entry),
            conjugationTable,
            conjugationTable.Count > 0 ? UiText.Format(AppResources.Word_ConjNote, UiText.WordClassName(primaryClass)) : "");
    }

    private static List<EntryBadge> BuildBadges(DictionaryEntry entry, IReadOnlyList<WordClass> wordClasses, int? jlptLevel)
    {
        var badges = new List<EntryBadge>();
        if (entry.KanjiForms.Any(k => k.IsCommon) || entry.Readings.Any(r => r.IsCommon))
            badges.Add(new EntryBadge(AppResources.Common_CommonBadge, IsCommon: true, HueIndex: 0));
        if (jlptLevel is { } level)
            badges.Add(new EntryBadge(UiText.Format(AppResources.Common_JlptBadge, level), IsCommon: false, HueIndex: 4));

        var hue = 0;
        foreach (var wc in wordClasses.Distinct())
            badges.Add(new EntryBadge(UiText.WordClassName(wc), IsCommon: false, HueIndex: hue++));
        return badges;
    }

    /// <summary>One block per selected language that has data for the entry, read
    /// fresh from the preference so a Settings change applies on the next page.</summary>
    private List<TranslatedBlock> BuildTranslatedBlocks(DictionaryEntry entry)
    {
        var selected = TranslationPreferences.Selected;
        var senses = data.DictionaryRepository.GetTranslatedSenses(entry.Id, selected);

        var blocks = new List<TranslatedBlock>();
        foreach (var code in selected)
        {
            var items = senses.Where(s => s.Lang == code).OrderBy(s => s.Order)
                .Select(s => new SenseItem(0, string.Join(" · ", s.Glosses), null)).ToList();
            if (items.Count > 0 && TranslationLanguages.Find(code) is { } language)
                blocks.Add(new TranslatedBlock(language.Endonym, items));
        }

        return blocks;
    }

    /// <summary>One line per sense, numbered by its position in the entry. Runs of
    /// adjacent senses with the same parts of speech share a group header, so the
    /// numbers read continuously across groups (1-3, 4, 5-6).</summary>
    private static List<SenseGroup> BuildSenseGroups(DictionaryEntry entry)
    {
        var groups = new List<SenseGroup>();
        List<SenseItem>? items = null;
        IReadOnlyList<string>? runTags = null;

        for (var i = 0; i < entry.Senses.Count; i++)
        {
            var sense = entry.Senses[i];
            if (items is null || !sense.PartOfSpeechTags.SequenceEqual(runTags!))
            {
                items = [];
                runTags = sense.PartOfSpeechTags;
                groups.Add(new SenseGroup(runTags.Select(TagChip.For).ToList(), AppResources.Word_SenseOther.ToUpperInvariant(), items));
            }

            var note = sense.MiscTags.Count > 0 ? string.Join(", ", sense.MiscTags) : null;
            items.Add(new SenseItem(i + 1, string.Join(" · ", sense.Glosses), note));
        }

        return groups;
    }

    // Everything except the headline pair. For words usually written in kana the
    // headline is the reading, so every kanji spelling (乍ら for ながら) lands here.
    private static List<FormChip> BuildOtherForms(DictionaryEntry entry)
    {
        var primaryText = entry.PrimaryText;
        var primaryReading = entry.PrimaryReading;

        return entry.KanjiForms.Where(k => k.Text != primaryText).Select(k => new FormChip(k.Text, AppResources.Word_AlternateForm))
            .Concat(entry.Readings.Where(r => r.Text != primaryReading).Select(r => new FormChip(r.Text, AppResources.Word_AlternateReading)))
            .ToList();
    }

    private List<CompoundRow> BuildCompounds(DictionaryEntry entry)
    {
        // Best-effort "related words": other entries sharing a kanji from this
        // headword (see DictionaryRepository.FindRelatedByKanji). The kanji take
        // turns filling the slots, best match first, so 学校 shows words with 校
        // too instead of eight with 学.
        var kanji = entry.PrimaryText.Where(IsKanji).Select(c => c.ToString()).Distinct().ToList();
        if (kanji.Count == 0) return [];

        var candidates = kanji
            .Select(k => data.DictionaryRepository.FindRelatedByKanji(k, entry.Id, CompoundsLimit))
            .ToList();

        var compounds = new List<CompoundRow>();
        var seen = new HashSet<int>();
        for (var rank = 0; compounds.Count < CompoundsLimit && candidates.Any(c => rank < c.Count); rank++)
        {
            foreach (var ids in candidates)
            {
                if (compounds.Count >= CompoundsLimit) break;
                if (rank >= ids.Count || !seen.Add(ids[rank])) continue;
                if (data.DictionaryRepository.GetEntry(ids[rank]) is not { } related) continue;

                var gloss = related.MeaningGlosses.FirstOrDefault() ?? "";
                compounds.Add(new CompoundRow(related.Id, related.PrimaryText, related.PrimaryReading, gloss));
            }
        }

        return compounds;
    }

    private List<ExampleCard> BuildExamples(DictionaryEntry entry)
    {
        var sentences = data.DictionaryRepository.GetExampleSentences(entry.Id, ExamplesLimit);
        var highlightCandidates = ExampleHighlighter.Candidates(entry, data.DictionaryRepository.GetEntryWordClasses(entry.Id));

        var selected = TranslationPreferences.Selected;
        var translations = data.DictionaryRepository.GetSentenceTranslations(sentences.Select(s => s.Id).ToList(), selected)
            .ToLookup(t => t.SentenceId);

        var examples = new List<ExampleCard>();
        foreach (var sentence in sentences)
        {
            var lines = selected
                .Select(code => (Language: TranslationLanguages.Find(code), Translation: translations[sentence.Id].FirstOrDefault(t => t.Lang == code)))
                .Where(x => x.Language != null && x.Translation != null)
                .Select(x => new TranslationLine(x.Language!.Badge, x.Translation!.Text))
                .ToList();

            var text = sentence.Japanese;
            if (ExampleHighlighter.Find(text, highlightCandidates) is not var (index, length))
            {
                examples.Add(new ExampleCard(sentence.Id, text, "", "", sentence.English, lines));
                continue;
            }

            examples.Add(new ExampleCard(sentence.Id, text[..index], text.Substring(index, length), text[(index + length)..], sentence.English, lines));
        }

        return examples;
    }

    private List<KanjiCard> BuildKanjiCards(DictionaryEntry entry)
    {
        var characters = (entry.KanjiForms.FirstOrDefault()?.Text ?? "")
            .Where(IsKanji)
            .Select(c => c.ToString())
            .Distinct();

        var cards = new List<KanjiCard>();
        foreach (var character in characters)
        {
            var info = data.DictionaryRepository.GetKanjiInfo(character);
            if (info == null) continue;

            var strokes = data.DictionaryRepository.GetKanjiStrokes(character).Select(s => s.SvgPath).ToList();
            cards.Add(new KanjiCard
            {
                Character = character,
                Meanings = string.Join(", ", info.Meanings),
                OnReadings = info.OnReadings.Count > 0 ? string.Join("、", info.OnReadings) : "—",
                KunReadings = info.KunReadings.Count > 0 ? string.Join("、", info.KunReadings) : "—",
                FreqLabel = info.FrequencyRank is { } f ? UiText.Format(AppResources.Word_Freq, f) : AppResources.Word_FreqNone,
                JlptLabel = info.JlptN is { } n ? UiText.Format(AppResources.Common_JlptBadge, n) : "",
                StrokePaths = strokes,
            });
        }

        return cards;
    }

    private static IReadOnlyList<ConjugationTableRow> BuildConjugationTable(DictionaryEntry entry, WordClass wordClass)
    {
        if (wordClass == WordClass.Other) return [];

        var rows = Deinflector.GetConjugationTable(
            entry.PrimaryText, entry.PrimaryReading, wordClass, Deinflector.VariantFor(entry, wordClass));
        var stem = ConjugationTableRow.CommonStem(rows);
        var isAdjective = wordClass is WordClass.IAdjective or WordClass.NaAdjective;
        return rows.Select(row => ConjugationTableRow.From(row, stem, isAdjective)).ToList();
    }

    private static bool IsKanji(char c) => c is >= '一' and <= '鿿';
}
