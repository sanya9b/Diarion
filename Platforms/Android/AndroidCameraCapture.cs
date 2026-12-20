using System;
using System.IO;
using System.Threading.Tasks;
using Android.Content;
using Android.Content.PM;
using AndroidX.Activity.Result;
using AndroidApp = Android.App.Application;
using AndroidUri = Android.Net.Uri;
using JavaFile = Java.IO.File;

namespace Diarion.Services;

/// <summary>What came of asking the phone's camera app for one picture.</summary>
/// <param name="Picture">The picture as the camera wrote it; null when there is none.</param>
/// <param name="NoCameraApp">True when the phone has no app that takes a picture for another app.</param>
public sealed record AndroidCameraShot(byte[]? Picture, bool NoCameraApp = false);

/// <summary>
/// One picture from the phone's own camera app (spec 24, step F), with no camera permission.
/// <para>
/// The app does not open the camera itself: it asks the system's camera app for a picture and gets
/// a file back. Android asks for the CAMERA permission only of an app that declares it, and this
/// one does not, so the manifest's allowlist is untouched and the person sees no permission
/// prompt. .NET MAUI's own <c>MediaPicker.CapturePhotoAsync</c> is not used on Android for exactly
/// that reason: it demands the permission declared.
/// </para>
/// <para>
/// The camera app writes into a file in this app's cache, handed over as a one-time address by the
/// file provider .NET MAUI already ships (<c>${applicationId}.fileProvider</c>, whose paths cover
/// the cache folder). The file is read and deleted as soon as the camera comes back; what a killed
/// process left behind is deleted before the next picture.
/// </para>
/// </summary>
/// <remarks>
/// Launched through the AndroidX activity-result API registered by <c>MainActivity</c> at
/// creation, as the folder picker of the backups is.
/// </remarks>
public static class AndroidCameraCapture
{
    private const string Folder = "meal-camera";

    private static readonly object Gate = new();
    private static TaskCompletionSource<bool>? _pending;

    /// <summary>Set once by <c>MainActivity.OnCreate</c>; null until the activity exists.</summary>
    public static ActivityResultLauncher? Launcher { get; set; }

    /// <summary>True when the phone says it has a camera at all, front or back.</summary>
    public static bool HasCamera
    {
        get
        {
            try
            {
                return AndroidApp.Context.PackageManager?.HasSystemFeature(PackageManager.FeatureCameraAny) == true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Opens the camera app and waits for it. Call on the main thread.</summary>
    public static async Task<AndroidCameraShot> TakeAsync()
    {
        var launcher = Launcher ?? throw new InvalidOperationException("The camera is not registered yet.");
        var context = AndroidApp.Context;

        var folder = new JavaFile(context.CacheDir, Folder);
        Empty(folder);
        folder.Mkdirs();

        var file = new JavaFile(folder, $"{Guid.NewGuid():N}.jpg");
        var address = AndroidX.Core.Content.FileProvider.GetUriForFile(context, context.PackageName + ".fileProvider", file)
            ?? throw new InvalidOperationException("No address for the camera's picture.");

        TaskCompletionSource<bool> tcs;
        lock (Gate)
        {
            _pending?.TrySetResult(false);
            tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending = tcs;
        }

        try
        {
            launcher.Launch(address);
        }
        catch (ActivityNotFoundException)
        {
            lock (Gate)
            {
                if (ReferenceEquals(_pending, tcs)) _pending = null;
            }

            return new AndroidCameraShot(null, NoCameraApp: true);
        }

        var taken = await tcs.Task;
        try
        {
            if (!taken || !file.Exists() || file.Length() == 0) return new AndroidCameraShot(null);

            return new AndroidCameraShot(await File.ReadAllBytesAsync(file.AbsolutePath));
        }
        finally
        {
            Empty(folder);
        }
    }

    /// <summary>Called from the activity-result callback registered in <c>MainActivity</c>.</summary>
    public static void OnResult(bool taken)
    {
        TaskCompletionSource<bool>? tcs;
        lock (Gate)
        {
            tcs = _pending;
            _pending = null;
        }

        tcs?.TrySetResult(taken);
    }

    private static void Empty(JavaFile folder)
    {
        try
        {
            var files = folder.ListFiles();
            if (files is null) return;

            foreach (var file in files) file.Delete();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The camera's folder was not emptied: {ex}");
        }
    }
}
