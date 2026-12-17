using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;

using JapaneseDictionary.Core.Data;
using JapaneseDictionary.Core.Search;
using JapaneseDictionary.Resources.Localization;
using JapaneseDictionary.Services;

namespace JapaneseDictionary;

/// <summary>
/// The home screen widget showing the word of the day (the same one as the search
/// page's card: both go through <see cref="DailyWord.Resolve"/>). Runs from
/// <see cref="DailyWordWidgetProvider"/>, often with no app UI and so no MAUI DI, so it
/// opens its own read-only connection to the extracted dictionary and closes it again.
/// Refreshes through an inexact alarm just after midnight, with the provider's
/// updatePeriodMillis as the fallback, and whenever the app asks
/// (<see cref="RequestUpdate"/>). Needs no permissions.
/// </summary>
public static class DailyWordWidget
{
    internal const string RefreshAction = "com.aitorsansal.japanesedictionary.action.DAILY_WORD_REFRESH";

    private const string LogTag = "DailyWordWidget";

    // Below these sizes (dp) the widget only shows the word and its badge, and on a
    // single short row not even the caption.
    private const int CompactWidthDp = 180;
    private const int CompactHeightDp = 90;
    private const int HeaderlessHeightDp = 70;
    private const int HorizontalPaddingDp = 32;

    private sealed record Word(int EntryId, string Text, string Reading, string Gloss, int? JlptLevel);

    /// <summary>Asks every placed widget to redraw: the pools or theme changed, or the
    /// dictionary has just become available. Does nothing when no widget is placed.</summary>
    public static void RequestUpdate()
    {
        var context = Android.App.Application.Context;
        if (WidgetIds(context).Length == 0) return;
        context.SendBroadcast(RefreshIntent(context));
    }

    internal static void Render(Context context, int[]? appWidgetIds)
    {
        try
        {
            var manager = AppWidgetManager.GetInstance(context)!;
            var ids = appWidgetIds ?? WidgetIds(context);
            if (ids.Length == 0) return;

            // .NET caches the local time zone; a change (travel, TIMEZONE_CHANGED)
            // would otherwise keep the old day.
            TimeZoneInfo.ClearCachedData();
            var word = LoadWord(DateOnly.FromDateTime(DateTime.Now));
            var theme = ThemeService.StoredPreference;

            foreach (var id in ids)
                manager.UpdateAppWidget(id, BuildViews(context, manager.GetAppWidgetOptions(id), word, theme));

            ScheduleMidnightRefresh(context);
        }
        catch (Exception e)
        {
            // A broken refresh leaves yesterday's word up; crashing the app's process
            // from a background broadcast would be worse.
            Android.Util.Log.Error(LogTag, e.ToString());
        }
    }

    internal static void CancelMidnightRefresh(Context context) =>
        AlarmManager(context).Cancel(RefreshPendingIntent(context));

    /// <summary>Null until the app has extracted the dictionary once (the version file
    /// is only written after a complete copy).</summary>
    private static Word? LoadWord(DateOnly date)
    {
        if (!File.Exists(DatabaseInitializer.DictionaryDatabasePath) || !File.Exists(DatabaseInitializer.InstalledVersionPath))
            return null;

        using var repo = new DictionaryRepository(DatabaseInitializer.DictionaryDatabasePath);
        if (DailyWord.Resolve(repo, date, DailyWordPreferences.Selected) is not { } resolved) return null;
        var (entry, jlpt) = resolved;
        return new Word(entry.Id, entry.PrimaryText, entry.PrimaryReading, entry.MeaningGlosses.FirstOrDefault() ?? "", jlpt);
    }

    private static RemoteViews BuildViews(Context context, Bundle? options, Word? word, ThemePreference theme)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.daily_word_widget);
        ApplyPinnedTheme(context, views, theme);
        views.SetTextViewText(Resource.Id.widget_caption, AppResources.Search_WordOfTheDay);

        var widthDp = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) is > 0 and var w ? w : 250;
        var heightDp = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) is > 0 and var h ? h : 110;
        var compact = widthDp < CompactWidthDp || heightDp < CompactHeightDp;
        views.SetViewVisibility(Resource.Id.widget_header, heightDp < HeaderlessHeightDp ? ViewStates.Gone : ViewStates.Visible);

        if (word == null)
        {
            Show(views, Resource.Id.widget_placeholder, true);
            Show(views, Resource.Id.widget_word, false);
            Show(views, Resource.Id.widget_reading, false);
            Show(views, Resource.Id.widget_gloss, false);
            Show(views, Resource.Id.widget_badge, false);
            views.SetTextViewText(Resource.Id.widget_placeholder, AppResources.Widget_OpenAppFirst);
            views.SetOnClickPendingIntent(Resource.Id.widget_root, OpenAppPendingIntent(context, entryId: null));
            return views;
        }

        Show(views, Resource.Id.widget_placeholder, false);
        var maxWidthPx = (int)((widthDp - HorizontalPaddingDp) * context.Resources!.DisplayMetrics!.Density);

        views.SetImageViewBitmap(Resource.Id.widget_word,
            DailyWordWidgetRenderer.DrawText(context, word.Text, compact ? 22 : 27, maxWidthPx));
        Show(views, Resource.Id.widget_word, true);

        var showReading = !compact && word.Reading != word.Text;
        if (showReading)
            views.SetImageViewBitmap(Resource.Id.widget_reading, DailyWordWidgetRenderer.DrawText(context, word.Reading, 15, maxWidthPx));
        Show(views, Resource.Id.widget_reading, showReading);

        views.SetTextViewText(Resource.Id.widget_gloss, word.Gloss);
        Show(views, Resource.Id.widget_gloss, !compact && word.Gloss.Length > 0);

        if (word.JlptLevel is { } level)
            views.SetTextViewText(Resource.Id.widget_badge, UiText.Format(AppResources.Common_JlptBadge, level));
        Show(views, Resource.Id.widget_badge, word.JlptLevel != null);

        // The word and reading are pictures, so the whole widget carries the text
        // for screen readers.
        views.SetContentDescription(Resource.Id.widget_root,
            string.Join(", ", new[] { AppResources.Search_WordOfTheDay, word.Text, showReading ? word.Reading : "", word.Gloss }.Where(s => s.Length > 0)));
        views.SetOnClickPendingIntent(Resource.Id.widget_root, OpenAppPendingIntent(context, word.EntryId));
        return views;
    }

    private static void Show(RemoteViews views, int viewId, bool visible) =>
        views.SetViewVisibility(viewId, visible ? ViewStates.Visible : ViewStates.Gone);

    /// <summary>With the app's theme following the system, the layout's night-aware
    /// resources already apply, and the launcher swaps them itself. A pinned Light or
    /// Dark theme is set here, overriding them.</summary>
    private static void ApplyPinnedTheme(Context context, RemoteViews views, ThemePreference theme)
    {
        if (theme == ThemePreference.System) return;
        var dark = theme == ThemePreference.Dark;
        Android.Graphics.Color Color(int light, int darkColor) => new(context.GetColor(dark ? darkColor : light));

        views.SetInt(Resource.Id.widget_root, "setBackgroundResource",
            dark ? Resource.Drawable.daily_word_widget_background_dark : Resource.Drawable.daily_word_widget_background_light);
        views.SetInt(Resource.Id.widget_badge, "setBackgroundResource",
            dark ? Resource.Drawable.daily_word_widget_badge_dark : Resource.Drawable.daily_word_widget_badge_light);
        views.SetInt(Resource.Id.widget_word, "setColorFilter", Color(Resource.Color.widgetInkLight, Resource.Color.widgetInkDark).ToArgb());
        views.SetInt(Resource.Id.widget_reading, "setColorFilter", Color(Resource.Color.widgetReadingAccentLight, Resource.Color.widgetReadingAccentDark).ToArgb());
        views.SetTextColor(Resource.Id.widget_caption, Color(Resource.Color.widgetInkSecondaryLight, Resource.Color.widgetInkSecondaryDark));
        views.SetTextColor(Resource.Id.widget_badge, Color(Resource.Color.widgetBadgeTextLight, Resource.Color.widgetBadgeTextDark));
        views.SetTextColor(Resource.Id.widget_gloss, Color(Resource.Color.widgetGlossBodyLight, Resource.Color.widgetGlossBodyDark));
        views.SetTextColor(Resource.Id.widget_placeholder, Color(Resource.Color.widgetGlossBodyLight, Resource.Color.widgetGlossBodyDark));
    }

    /// <summary>Same launch as the Look Up popup's "Open in Shirabe": NewTask +
    /// ClearTop + SingleTop reuse a running MainActivity through OnNewIntent.</summary>
    private static PendingIntent OpenAppPendingIntent(Context context, int? entryId)
    {
        var intent = new Intent(context, typeof(MainActivity));
        if (entryId is { } id) intent.PutExtra(MainActivity.EntryIdExtra, id);
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        return PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    /// <summary>Inexact and not waking the device (RTC): the widget is only seen with
    /// the screen on, and an inexact alarm needs no permission.</summary>
    private static void ScheduleMidnightRefresh(Context context)
    {
        var nextMidnight = new DateTimeOffset(DateTime.Today.AddDays(1).AddMinutes(1)).ToUnixTimeMilliseconds();
        AlarmManager(context).Set(AlarmType.Rtc, nextMidnight, RefreshPendingIntent(context));
    }

    private static AlarmManager AlarmManager(Context context) =>
        (AlarmManager)context.GetSystemService(Context.AlarmService)!;

    private static Intent RefreshIntent(Context context) =>
        new Intent(context, typeof(DailyWordWidgetProvider)).SetAction(RefreshAction)!;

    private static PendingIntent RefreshPendingIntent(Context context) =>
        PendingIntent.GetBroadcast(context, 0, RefreshIntent(context), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

    private static int[] WidgetIds(Context context) =>
        AppWidgetManager.GetInstance(context)?.GetAppWidgetIds(
            new ComponentName(context, Java.Lang.Class.FromType(typeof(DailyWordWidgetProvider)))) ?? [];
}
