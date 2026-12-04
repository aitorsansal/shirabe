using System.Reflection;

namespace JapaneseDictionary.Services;

/// <summary>
/// Cuts a Shell that has left the screen for good (its activity was destroyed,
/// or a language change replaced it) off from app-wide theme changes.
/// </summary>
/// <remarks>
/// Every Shell subscribes to <see cref="Application.RequestedThemeChanged"/> and
/// never unsubscribes. The subscription is weak, so a retired Shell keeps
/// receiving theme changes until the GC happens to collect it, and by then its
/// section renderers are torn down: the next theme switch threw a
/// NullReferenceException in ShellSectionRenderer.SetAppearance, which also
/// stopped the remaining subscribers from hearing about the change. MAUI 10 has
/// no public way to detach it, so the Shell's own private handler is looked up
/// by name. If a future MAUI renames it, the lookup finds nothing and this does
/// nothing, which is the old behaviour.
/// </remarks>
internal static class ShellLifetime
{
    private static readonly MethodInfo? ThemeChangedHandler = typeof(Shell).GetMethod(
        "OnRequestedThemeChanged", BindingFlags.Instance | BindingFlags.NonPublic,
        [typeof(object), typeof(AppThemeChangedEventArgs)]);

    public static void StopThemeUpdates(Page? page)
    {
        if (page is not Shell shell || ThemeChangedHandler is null || Application.Current is not { } app)
            return;

        var handler = (EventHandler<AppThemeChangedEventArgs>)Delegate.CreateDelegate(
            typeof(EventHandler<AppThemeChangedEventArgs>), shell, ThemeChangedHandler);
        app.RequestedThemeChanged -= handler;    }
}
