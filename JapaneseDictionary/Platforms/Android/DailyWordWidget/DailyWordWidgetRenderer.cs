using Android.Content;
using Android.Graphics;
using Android.Util;

using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;

namespace JapaneseDictionary;

/// <summary>
/// Draws the widget's Japanese text as bitmaps, since RemoteViews can't use the app's
/// Noto Serif JP. The text is white on transparent so the layout (or a pinned theme)
/// can tint it, which also means a day/night switch doesn't need a redraw.
/// </summary>
internal static class DailyWordWidgetRenderer
{
    private const string FontAsset = "NotoSerifJP-SemiBold.ttf";

    private static Typeface? typeface;

    /// <summary>A one-line bitmap of <paramref name="text"/> at <paramref name="textSizeSp"/>,
    /// shrunk to fit <paramref name="maxWidthPx"/> when it's wider.</summary>
    public static Bitmap DrawText(Context context, string text, float textSizeSp, int maxWidthPx)
    {
        using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.SubpixelText);
        paint.Color = Color.White;
        paint.SetTypeface(Font(context));
        paint.TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, textSizeSp, context.Resources!.DisplayMetrics);

        var width = paint.MeasureText(text);
        if (maxWidthPx > 0 && width > maxWidthPx)
        {
            paint.TextSize *= maxWidthPx / width;
            width = paint.MeasureText(text);
        }

        var metrics = paint.GetFontMetrics()!;
        var bitmap = Bitmap.CreateBitmap(
            Math.Max(1, (int)Math.Ceiling(width)),
            Math.Max(1, (int)Math.Ceiling(metrics.Descent - metrics.Ascent)),
            Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        canvas.DrawText(text, 0, -metrics.Ascent, paint);
        return bitmap;
    }

    private static Typeface Font(Context context)
    {
        if (typeface != null) return typeface;
        try
        {
            typeface = Typeface.CreateFromAsset(context.Assets, FontAsset);
        }
        catch (Java.Lang.RuntimeException)
        {
            typeface = Typeface.Serif;
        }
        return typeface!;
    }
}
