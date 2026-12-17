using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;

namespace JapaneseDictionary;

/// <summary>
/// The home screen widget's receiver. The Java name is fixed because placed widgets
/// are bound to it: a generated (hashed) name would change with the namespace and
/// silently empty every widget users have on their screens.
/// </summary>
[BroadcastReceiver(Name = "com.aitorsansal.japanesedictionary.DailyWordWidgetProvider", Exported = true, Label = "@string/daily_word_widget_label")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[IntentFilter([Intent.ActionTimeChanged, Intent.ActionTimezoneChanged])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/daily_word_widget_info")]
public sealed class DailyWordWidgetProvider : AppWidgetProvider
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context != null && intent?.Action is DailyWordWidget.RefreshAction or Intent.ActionTimeChanged or Intent.ActionTimezoneChanged)
        {
            Update(context, null);
            return;
        }

        base.OnReceive(context, intent);
    }

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context != null) Update(context, appWidgetIds);
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Bundle? newOptions)
    {
        if (context != null) Update(context, [appWidgetId]);
    }

    public override void OnDisabled(Context? context)
    {
        if (context != null) DailyWordWidget.CancelMidnightRefresh(context);
    }

    // Opening the dictionary and drawing the bitmaps is too slow for the main
    // thread, so the broadcast is kept alive with GoAsync until the work is done.
    private void Update(Context context, int[]? appWidgetIds)
    {
        var pending = GoAsync();
        var appContext = context.ApplicationContext ?? context;
        Task.Run(() =>
        {
            try
            {
                DailyWordWidget.Render(appContext, appWidgetIds);
            }
            finally
            {
                pending?.Finish();
            }
        });
    }
}
