using Android.Content;
using Android.Content.PM;

using JapaneseDictionary.Core.Export;
using JapaneseDictionary.Resources.Localization;

namespace JapaneseDictionary;

public enum PracticeAppStatus
{
    Absent,
    TooOld,
    Ok,
}

public static class PracticeApp
{
    private const string Package = "com.aitorsansal.nihongonopractise";
    private const long ImportMinVersionCode = 24;
    private const long EntryMinVersionCode = 25;
    private const string ExtraPrefix = "com.aitorsansal.companion.";

    public static PracticeAppStatus GetStatus() => GetStatus(ImportMinVersionCode);
    public static PracticeAppStatus GetEntryStatus() => GetStatus(EntryMinVersionCode);

    private static PracticeAppStatus GetStatus(long minimumVersion)
    {
        try
        {
            using var info = Android.App.Application.Context.PackageManager!.GetPackageInfo(Package, (PackageInfoFlags)0);
            var version = OperatingSystem.IsAndroidVersionAtLeast(28) ? info!.LongVersionCode : info!.VersionCode;
            return version >= minimumVersion ? PracticeAppStatus.Ok : PracticeAppStatus.TooOld;
        }
        catch (PackageManager.NameNotFoundException)
        {
            return PracticeAppStatus.Absent;
        }
    }

    public static async Task<PracticeAppStatus> SendAsync(byte[] json, Guid requestId)
    {
        var directory = Path.Combine(FileSystem.CacheDirectory, "companion");
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{requestId:D}.json");
        await File.WriteAllBytesAsync(path, json);

        var context = Android.App.Application.Context;
        using var file = new Java.IO.File(path);
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(context, $"{context.PackageName}.companion.files", file);
        using var intent = new Intent("com.aitorsansal.nihongonopractise.action.IMPORT_WORDS");
        intent.SetPackage(Package);
        intent.SetDataAndType(uri, "application/json");
        intent.PutExtra(CompanionIntents.VersionExtra, 1);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        try
        {
            context.StartActivity(intent);
            return PracticeAppStatus.Ok;
        }
        catch (ActivityNotFoundException)
        {
            return PracticeAppStatus.TooOld;
        }
    }

    public static PracticeAppStatus OpenEntry(CompanionExport.PracticeEntry entry)
    {
        var status = GetEntryStatus();
        if (status != PracticeAppStatus.Ok) return status;

        using var intent = new Intent("com.aitorsansal.nihongonopractise.action.PRACTISE_ENTRY");
        intent.SetPackage(Package);
        intent.PutExtra(CompanionIntents.VersionExtra, CompanionIntents.SupportedVersion);
        intent.PutExtra(ExtraPrefix + "SOURCE", "jmdict");
        intent.PutExtra(ExtraPrefix + "ENTRY_ID", entry.EntryId);
        intent.PutExtra(ExtraPrefix + "FORM", entry.Form);
        intent.PutExtra(CompanionIntents.ReadingExtra, entry.Reading);
        if (entry.GlossesJson is { } glosses) intent.PutExtra(ExtraPrefix + "GLOSSES_JSON", glosses);
        if (entry.JlptLevel is { } jlpt) intent.PutExtra(ExtraPrefix + "JLPT", jlpt);
        if (entry.GlossesJson != null || entry.JlptLevel != null)
            intent.PutExtra(ExtraPrefix + "ATTRIBUTION", entry.Attribution);
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        try
        {
            Android.App.Application.Context.StartActivity(intent);
            return PracticeAppStatus.Ok;
        }
        catch (ActivityNotFoundException)
        {
            return PracticeAppStatus.TooOld;
        }
    }

    public static async Task ShowAvailabilityPromptAsync(PracticeAppStatus status, bool singleEntry = false)
    {
        var absent = status == PracticeAppStatus.Absent;
        var title = absent
            ? (singleEntry ? AppResources.Word_PractiseInNnp : AppResources.Lists_SendAbsentTitle)
            : AppResources.Lists_SendUpdateTitle;
        var body = singleEntry
            ? (absent ? AppResources.Word_PractiseAbsent : AppResources.Word_PractiseUpdate)
            : (absent ? AppResources.Lists_SendAbsentBody : AppResources.Lists_SendUpdateBody);
        var accepted = await Shell.Current.DisplayAlertAsync(title, body,
            absent ? AppResources.Lists_SendGetIt : AppResources.Lists_SendUpdateAction,
            AppResources.Common_Cancel);
        if (accepted) await OpenStoreAsync();
    }

    public static bool TryOpen()
    {
        var context = Android.App.Application.Context;
        using var intent = context.PackageManager!.GetLaunchIntentForPackage(Package);
        if (intent == null) return false;
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        try
        {
            context.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }

    public static async Task OpenStoreAsync()
    {
        try
        {
            if (!await Launcher.TryOpenAsync($"market://details?id={Package}"))
                await Launcher.OpenAsync($"https://play.google.com/store/apps/details?id={Package}");
        }
        catch (Exception)
        {
            // No store and no browser; nothing useful to show.
        }
    }
}
