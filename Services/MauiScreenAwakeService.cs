using System;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;

namespace Diarion.Services;

/// <summary>Keeps the display on through the platform's own switch (a workout is watched, not touched).</summary>
public sealed class MauiScreenAwakeService : IScreenAwakeService
{
    public void KeepAwake(bool keepAwake) => MainThread.BeginInvokeOnMainThread(() =>
    {
        try
        {
            DeviceDisplay.Current.KeepScreenOn = keepAwake;
        }
        catch (Exception ex)
        {
            // A screen that may dim is an inconvenience; an error here would end a workout midway.
            System.Diagnostics.Debug.WriteLine($"KeepScreenOn({keepAwake}) failed: {ex.Message}");
        }
    });
}
