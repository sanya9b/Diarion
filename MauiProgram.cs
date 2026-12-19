using CommunityToolkit.Maui;
using Diarion.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using Plugin.LocalNotification;

namespace Diarion;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		// First thing, before any service is built: from here on a managed crash leaves a report
		// behind instead of just a dead process. Constructed by hand rather than resolved, because
		// the container it would come from does not exist yet — and the window where the app is
		// still assembling itself is exactly where the interesting failures live.
		var crashReporter = new Diarion.Diagnostics.CrashReporter(
			new Diarion.Services.MauiFileSystemService(),
			AppInfo.Current.VersionString);
		Diarion.Services.CrashHandlerInstaller.Install(crashReporter);

		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.UseMauiCommunityToolkit()
			.UseLocalNotification()
			// A home-screen widget opens the app with a diarion:// link (spec 20, D3). Info.plist
			// declares the scheme; the deep-link service navigates once the Shell is up and the
			// lock, if any, is down. Android hands the same link over as an intent extra instead.
			.ConfigureLifecycleEvents(events =>
			{
#if IOS
				// Three ways in, because with scenes (required by the iOS 27 SDK) UIKit hands a link to
				// the scene and not to the application: a tap that starts the app arrives with the
				// scene's connection options, a tap on a running app through SceneOpenUrl. OpenUrl is
				// the path of a build without the scene manifest and costs nothing to keep.
				events.AddiOS(ios => ios
					.OpenUrl((app, url, options) => Diarion.Services.Widgets.IosWidgetLinkEntry.Open(url))
					.SceneWillConnect((scene, session, options) => Diarion.Services.Widgets.IosWidgetLinkEntry.Open(options.UrlContexts))
					.SceneOpenUrl((scene, contexts) => Diarion.Services.Widgets.IosWidgetLinkEntry.Open(contexts))
					// The card of a workout (spec 22, R14) is kept by the system and outlives the app. A
					// card found at launch belongs to a session nobody runs any more; an app that is
					// being terminated takes its card along while it still can.
					.FinishedLaunching((app, options) =>
					{
						Diarion.Services.Workouts.IosWorkoutLiveActivity.EndLeftOver();
						return true;
					})
					.WillTerminate(app => Diarion.Services.Workouts.IosWorkoutLiveActivity.EndNow()));
#endif
			})
			// The note editor's line: a field that draws bold as bold. See Controls/Handlers.
			.ConfigureMauiHandlers(handlers =>
				handlers.AddHandler<Diarion.Controls.RichTextBlock, Diarion.Controls.Handlers.RichTextBlockHandler>())
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("Montserrat-Regular.ttf", "OpenSansRegular"); // Alias kept for compatibility with Styles
				fonts.AddFont("Montserrat-SemiBold.ttf", "OpenSansSemibold");
				fonts.AddFont("Lora-Italic.ttf", "LoraItalic");
				fonts.AddFont("Parisienne-Regular.ttf", "Parisienne");
				fonts.AddFont("MarckScript-Regular.ttf", "MarckScript");
			});

#if DEBUG
		builder.Logging.AddDebug();
#endif

		// -- DEPENDENCY INJECTION --
		// The same instance the hooks above write through, so the settings screen reads the very
		// report those hooks produced rather than a second view of the same file.
		builder.Services.AddSingleton<Diarion.Diagnostics.ICrashReporter>(crashReporter);

		builder.Services
			.AddCoreServices()
			.AddAppViewModels()
			.AddAppViews();

		// Remove native borders and underlines for all Entries and Editors globally
		Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("Borderless", (handler, view) =>
		{
#if ANDROID
			if (handler?.PlatformView != null)
			{
				handler.PlatformView.Background = null;
				handler.PlatformView.SetBackgroundColor(Android.Graphics.Color.Transparent);
				handler.PlatformView.SetPadding(0, 0, 0, 0);
			}
#elif IOS || MACCATALYST
			handler.PlatformView.BackgroundColor = UIKit.UIColor.Clear;
			handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
#elif WINDOWS
			handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
		});

		Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("Borderless", (handler, view) =>
		{
#if ANDROID
			if (handler?.PlatformView != null)
			{
				handler.PlatformView.Background = null;
				handler.PlatformView.SetBackgroundColor(Android.Graphics.Color.Transparent);
				handler.PlatformView.SetPadding(0, 0, 0, 0);
			}
#elif IOS || MACCATALYST
			handler.PlatformView.BackgroundColor = UIKit.UIColor.Clear;
#elif WINDOWS
			handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
		});

		Microsoft.Maui.Handlers.TimePickerHandler.Mapper.AppendToMapping("Borderless", (handler, view) =>
		{
#if ANDROID
			if (handler?.PlatformView != null)
			{
				handler.PlatformView.Background = null;
				handler.PlatformView.SetBackgroundColor(Android.Graphics.Color.Transparent);
				handler.PlatformView.SetPadding(0, 0, 0, 0);
			}
#elif IOS || MACCATALYST
			handler.PlatformView.BackgroundColor = UIKit.UIColor.Clear;
			// The native rounded-rect outline, as Entry already loses above. Windows draws these pickers
			// without a border, and the app wraps them in its own Field border where it wants one; on
			// iPhone the native outline sat inside that one and showed as a double frame once the Field
			// radius went to 12 (owner, TestFlight build 9, 2026-10-21).
			handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
#elif WINDOWS
			handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
		});

		Microsoft.Maui.Handlers.DatePickerHandler.Mapper.AppendToMapping("Borderless", (handler, view) =>
		{
#if ANDROID
			if (handler?.PlatformView != null)
			{
				handler.PlatformView.Background = null;
				handler.PlatformView.SetBackgroundColor(Android.Graphics.Color.Transparent);
				handler.PlatformView.SetPadding(0, 0, 0, 0);
			}
#elif IOS || MACCATALYST
			handler.PlatformView.BackgroundColor = UIKit.UIColor.Clear;
			// The native rounded-rect outline, as Entry already loses above. Windows draws these pickers
			// without a border, and the app wraps them in its own Field border where it wants one; on
			// iPhone the native outline sat inside that one and showed as a double frame once the Field
			// radius went to 12 (owner, TestFlight build 9, 2026-10-21).
			handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
#elif WINDOWS
			handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
		});

		var app = builder.Build();
		// Motion tokens read the reduce-motion preference through this one instance from here on.
		Diarion.Resources.Styles.Motion.Configure(app.Services.GetRequiredService<Diarion.Services.IMotionSettings>());
		// Spoken reminders are read aloud as their notification arrives (spec 19). Here and not in the
		// window: on Android the alarm wakes the application without one.
		app.Services.GetRequiredService<Diarion.Services.SpokenReminderDispatcher>().Start();
		return app;
	}
}
