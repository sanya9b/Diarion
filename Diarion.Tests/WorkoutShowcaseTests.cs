using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>Guards and access states for the tests of the workout screens.</summary>
internal static class WorkoutGuards
{
    public static readonly DateTime Later = new(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    public static readonly AccessState Plus = new(true, AccessTier.Plus, AccessSource.Subscription, Later, true);
    public static readonly AccessState Base = new(true, AccessTier.Base, AccessSource.Subscription, Later, true);
    public static readonly AccessState BaseOnTrial = new(true, AccessTier.Base, AccessSource.Trial, Later, true);

    /// <summary>The guard of every build before phase F: nobody is asked about the tier.</summary>
    public static IWorkoutAccess Open() =>
        new WorkoutAccess(new FixedEntitlementService(Base), new WorkoutAccessPolicy(PlusRequired: false));

    /// <summary>The guard of the release that has the Plus products, over a state the test moves.</summary>
    public static IWorkoutAccess Enforced(IEntitlementService entitlements) =>
        new WorkoutAccess(entitlements, new WorkoutAccessPolicy(PlusRequired: true));
}

/// <summary>
/// The showcase (spec 22, D14, R10): what the module's screen and the page of the plan show and do
/// for someone without Plus once the tier is asked about. The diary behind them is real and in
/// memory; "now" is Monday the 7th of December 2026.
/// </summary>
public class WorkoutShowcaseTests : IDisposable
{
    private const string Trial = "classic-circuit";
    private const string Locked = "core-stability";

    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Now = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Today = new(2026, 12, 7);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FixedEntitlementService _tier = new(WorkoutGuards.Base);
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly Mock<IWorkoutReminderService> _reminders = new();
    private readonly string _pictureFolder = Path.Combine(Path.GetTempPath(), "diarion-tests", Guid.NewGuid().ToString("N"));
    private readonly ExercisePictureStore _pictures;
    private WorkoutLaunch? _launched;
    private int _builderOpened;

    public WorkoutShowcaseTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _pictures = new ExercisePictureStore(_pictureFolder, "1");

        // Writing follows the same state the guard reads, as it does in the app.
        _access.SetupGet(a => a.CanWrite).Returns(() => _tier.Current.CanWrite);
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        _navigation.Setup(n => n.NavigateToAsync(WorkoutRoutes.Session, It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, p) => _launched = (WorkoutLaunch)p![WorkoutRoutes.LaunchParameter])
            .Returns(Task.CompletedTask);
        _navigation.Setup(n => n.NavigateToAsync(WorkoutRoutes.Builder, It.IsAny<IDictionary<string, object>?>()))
            .Callback(() => _builderOpened++)
            .Returns(Task.CompletedTask);
        _navigation.Setup(n => n.NavigateBackAsync()).Returns(Task.CompletedTask);
        _reminders.Setup(r => r.RefreshAsync()).Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
        if (Directory.Exists(_pictureFolder)) Directory.Delete(_pictureFolder, recursive: true);
    }

    private async Task<WorkoutsViewModel> Screen(IWorkoutAccess? gate = null)
    {
        var screen = new WorkoutsViewModel(
            Catalog, new WorkoutTimelineBuilder(Catalog), _workouts, _profiles, _access.Object,
            gate ?? WorkoutGuards.Enforced(_tier), _navigation.Object, _dialogs.Object, _pictures, _clock)
        {
            PictureStyle = "#E9E7E1/168"
        };
        await screen.LoadAsync();
        return screen;
    }

    private async Task<WorkoutPlanViewModel> PlanPage(IWorkoutAccess? gate = null)
    {
        var page = new WorkoutPlanViewModel(
            Catalog, _workouts, _access.Object, gate ?? WorkoutGuards.Enforced(_tier), _navigation.Object,
            _dialogs.Object, _clock, _reminders.Object);
        await page.LoadAsync();
        return page;
    }

    private static WorkoutProgramChoice Card(WorkoutsViewModel screen, string workoutId) =>
        screen.Programs.Single(p => p.Workout.Id == workoutId);

    private async Task<string?> InHand() => (await _profiles.GetUserProfileAsync()).WorkoutId;

    private async Task Remember(string workoutId)
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutId = workoutId;
        await _profiles.SaveUserProfileAsync(profile);
    }

    // ---- The marks -------------------------------------------------------------------------

    [Fact]
    public async Task WithoutPlus_EveryProgramButTheTrialOne_WearsTheMark_AndSoDoesTheBuilder()
    {
        var screen = await Screen();

        screen.Programs.Where(p => !p.IsLocked).Select(p => p.Workout.Id).Should().Equal(Trial);
        screen.IsBuilderLocked.Should().BeTrue();
        screen.TodayStartText.Should().Be(AppResources.WorkoutStartButton, "the workout in hand is the trial one");
    }

    [Fact]
    public async Task TheMark_IsSaidAloud_NotOnlyDrawn()
    {
        var screen = await Screen();

        Card(screen, Locked).SpokenName.Should().Be(Card(screen, Locked).Name + ", " + AppResources.WorkoutPlusBadge);
        Card(screen, Trial).SpokenName.Should().Be(Card(screen, Trial).Name, "the trial workout wears no mark");
        screen.NewWorkoutSpoken.Should().Be(AppResources.WorkoutsNewWorkout + ", " + AppResources.WorkoutPlusBadge);
    }

    [Fact]
    public async Task WithPlus_NothingIsSaidAboutTheMark()
    {
        _tier.Set(WorkoutGuards.Plus);

        var screen = await Screen();

        screen.Programs.Should().OnlyContain(p => p.SpokenName == p.Name);
        screen.NewWorkoutSpoken.Should().Be(AppResources.WorkoutsNewWorkout);
    }

    [Fact]
    public async Task WhileNobodyIsAskedAboutTheTier_NothingWearsAMark()
    {
        var screen = await Screen(WorkoutGuards.Open());

        screen.Programs.Should().OnlyContain(p => !p.IsLocked);
        screen.IsBuilderLocked.Should().BeFalse();
        screen.BeginText.Should().Be(AppResources.WorkoutStartButton);
        screen.TodayStartText.Should().Be(AppResources.WorkoutStartButton);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlusAndTheTrialOfAnySubscription_SeeNoMarks(bool plus)
    {
        _tier.Set(plus ? WorkoutGuards.Plus : WorkoutGuards.BaseOnTrial);

        var screen = await Screen();

        screen.Programs.Should().OnlyContain(p => !p.IsLocked);
        screen.IsBuilderLocked.Should().BeFalse();
    }

    [Fact]
    public async Task ABuiltWorkoutFromBetterDays_WearsTheMarkToo()
    {
        await _workouts.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "Ранкове", Exercises = ["squat", "plank", "push-up"], WorkSeconds = 40, RestSeconds = 15
        });

        var screen = await Screen();

        screen.Programs.Single(p => p.IsCustom).IsLocked.Should().BeTrue("the builder and what it built are Plus");
    }

    // ---- Looking at a workout only Plus starts ---------------------------------------------

    [Fact]
    public async Task APressOnALockedProgram_ShowsWhatItHolds_WithoutTakingItInHand()
    {
        var screen = await Screen();
        var card = Card(screen, Locked);
        var today = screen.TodayName;
        using var paywall = new PaywallRequests();

        await screen.OpenProgramCommand.ExecuteAsync(card);

        screen.IsPreviewOpen.Should().BeTrue("the showcase lets the workout be seen");
        screen.WorkoutName.Should().Be(WorkoutText.WorkoutName(Locked));
        screen.LengthText.Should().Be(card.LengthText);
        screen.ExercisesText.Should().Be(card.ExercisesText);
        screen.Preview.Should().NotBeEmpty();
        screen.BeginText.Should().Be(AppResources.WorkoutOpenWithPlus);
        paywall.Reasons.Should().BeEmpty("looking asks for nothing");

        card.IsSelected.Should().BeFalse();
        (await InHand()).Should().NotBe(Locked, "the day's leaf and the widget go on naming a workout the person can do");
        screen.TodayName.Should().Be(today);
        screen.TodayStartText.Should().Be(AppResources.WorkoutStartButton);
    }

    [Fact]
    public async Task TheButtonOfALockedList_LeadsToThePlusScreen_AndTheListStays()
    {
        var screen = await Screen();
        await screen.OpenProgramCommand.ExecuteAsync(Card(screen, Locked));
        using var paywall = new PaywallRequests();

        await screen.BeginCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        _launched.Should().BeNull();
        screen.IsPreviewOpen.Should().BeTrue("whoever comes back with Plus begins from the same list");
    }

    [Fact]
    public async Task BackWithPlus_TheSameListBegins_AndTheWorkoutIsInHand()
    {
        var screen = await Screen();
        await screen.OpenProgramCommand.ExecuteAsync(Card(screen, Locked));
        await screen.BeginCommand.ExecuteAsync(null);

        _tier.Set(WorkoutGuards.Plus);
        WeakReferenceMessenger.Default.Send(new PaywallClosedMessage());

        screen.BeginText.Should().Be(AppResources.WorkoutStartButton);
        screen.Programs.Should().OnlyContain(p => !p.IsLocked);
        screen.IsBuilderLocked.Should().BeFalse();

        await screen.BeginCommand.ExecuteAsync(null);

        _launched!.Workout.Id.Should().Be(Locked);
        (await InHand()).Should().Be(Locked);
        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Fact]
    public async Task BackWithoutPlus_TheMarksStay()
    {
        var screen = await Screen();
        await screen.OpenProgramCommand.ExecuteAsync(Card(screen, Locked));

        WeakReferenceMessenger.Default.Send(new PaywallClosedMessage());

        screen.BeginText.Should().Be(AppResources.WorkoutOpenWithPlus);
        Card(screen, Locked).IsLocked.Should().BeTrue();
    }

    [Fact]
    public async Task AfterLookingAtALockedProgram_TheListOfTheOneInHand_IsItsOwnAgain()
    {
        var screen = await Screen();
        await screen.OpenProgramCommand.ExecuteAsync(Card(screen, Locked));
        screen.ClosePreviewCommand.Execute(null);

        screen.StartCommand.Execute(null);

        screen.WorkoutName.Should().Be(WorkoutText.WorkoutName(Trial));
        screen.BeginText.Should().Be(AppResources.WorkoutStartButton);

        await screen.BeginCommand.ExecuteAsync(null);

        _launched!.Workout.Id.Should().Be(Trial);
    }

    [Fact]
    public async Task TheTrialWorkout_StartsWithoutPlus()
    {
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.OpenProgramCommand.ExecuteAsync(Card(screen, Trial));
        await screen.BeginCommand.ExecuteAsync(null);

        _launched!.Workout.Id.Should().Be(Trial);
        paywall.Reasons.Should().BeEmpty();
    }

    [Fact]
    public async Task AWorkoutInHandFromBetterDays_KeepsItsPlace_AndItsButtonsLeadToPlus()
    {
        // Chosen while everything was open: during the trial, with Plus, or before the tier was asked about.
        await Remember(Locked);
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        screen.TodayName.Should().Be(WorkoutText.WorkoutName(Locked), "the person's choice is not rewritten for them");
        screen.TodayStartText.Should().Be(AppResources.WorkoutOpenWithPlus);

        await screen.StartTodayCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeTrue();
        screen.BeginText.Should().Be(AppResources.WorkoutOpenWithPlus);

        await screen.BeginCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        _launched.Should().BeNull();
    }

    [Fact]
    public async Task ADayOfThePlanThatOnlyPlusStarts_IsLookedAt_NotTakenInHand()
    {
        // The plan was begun while everything was open; its first day is not the trial workout.
        var day = Catalog.Plans.Single(p => p.Id == "month").DaysOf(0, 3)[0].Workout;
        day.Should().NotBe(Trial);
        await _workouts.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], Today);
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        screen.TodayState.Should().Be(WorkoutTodayState.PlanDue);
        screen.TodayStartText.Should().Be(AppResources.WorkoutOpenWithPlus);

        await screen.StartTodayCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeTrue();
        screen.WorkoutName.Should().Be(WorkoutText.WorkoutName(day));
        screen.HasPlanNote.Should().BeTrue("the list still says which day of the plan it is");
        (await InHand()).Should().NotBe(day);

        await screen.BeginCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        _launched.Should().BeNull();
    }

    // ---- The builder -----------------------------------------------------------------------

    [Fact]
    public async Task TheBuilder_WithoutPlus_LeadsToThePlusScreen()
    {
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.NewWorkoutCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        _builderOpened.Should().Be(0);
    }

    // ---- The settings of the module (the owner, 2026-12-17) ---------------------------------

    [Fact]
    public async Task TheGear_WithoutPlus_WearsTheMark_AndLeadsToThePlusScreen()
    {
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.OpenSettingsCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Settings, It.IsAny<IDictionary<string, object>?>()), Times.Never);
        screen.IsSettingsLocked.Should().BeTrue();
        screen.SettingsSpoken.Should().Be(AppResources.WorkoutSettingsOpen + ", " + AppResources.WorkoutPlusBadge);
    }

    [Fact]
    public async Task TheGear_WithPlus_OpensTheSettings()
    {
        _tier.Set(WorkoutGuards.Plus);
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.OpenSettingsCommand.ExecuteAsync(null);

        paywall.Reasons.Should().BeEmpty();
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Settings, null), Times.Once);
        screen.IsSettingsLocked.Should().BeFalse();
        screen.SettingsSpoken.Should().Be(AppResources.WorkoutSettingsOpen);
    }

    [Fact]
    public async Task WithoutPlus_TheLevelTheWarmupAndTheStretchOfTheTrialWorkoutStayOpen()
    {
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels.First(l => !l.IsSelected));
        await screen.ToggleWarmupCommand.ExecuteAsync(null);
        await screen.ToggleStretchCommand.ExecuteAsync(null);

        paywall.Reasons.Should().BeEmpty("the owner kept these three in Base, 2026-12-17");
    }

    [Fact]
    public async Task TheBuilder_WithPlus_Opens()
    {
        _tier.Set(WorkoutGuards.Plus);
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.NewWorkoutCommand.ExecuteAsync(null);

        paywall.Reasons.Should().BeEmpty();
        _builderOpened.Should().Be(1);
    }

    [Fact]
    public async Task ABuiltWorkoutFromBetterDays_IsLookedAt_AndChangingItLeadsToPlus()
    {
        await _workouts.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "Ранкове", Exercises = ["squat", "plank", "push-up"], WorkSeconds = 40, RestSeconds = 15
        });
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.OpenProgramCommand.ExecuteAsync(screen.Programs.Single(p => p.IsCustom));

        screen.WorkoutName.Should().Be("Ранкове");
        screen.IsCustomWorkout.Should().BeTrue();

        await screen.EditWorkoutCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        _builderOpened.Should().Be(0);
    }

    // ---- A read-only diary -----------------------------------------------------------------

    [Fact]
    public async Task AReadOnlyDiary_IsOfferedPlus_ForWhatOnlyPlusOpens()
    {
        _tier.Set(AccessState.ReadOnly);
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        await screen.OpenProgramCommand.ExecuteAsync(Card(screen, Locked));

        screen.IsPreviewOpen.Should().BeTrue("the showcase is for everyone");
        paywall.Reasons.Should().BeEmpty();

        await screen.BeginCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(new[] { PaywallReason.PlusNeeded }, "Base would not open this workout");
        _launched.Should().BeNull();
    }

    [Fact]
    public async Task AReadOnlyDiary_IsOfferedTheSubscriptionItLacks_ForTheTrialWorkout()
    {
        _tier.Set(AccessState.ReadOnly);
        var screen = await Screen();
        using var paywall = new PaywallRequests();

        screen.StartCommand.Execute(null);

        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        screen.IsPreviewOpen.Should().BeFalse("spec 15's rule has no exception: a read-only diary starts nothing");
    }

    // ---- The page of the plan ----------------------------------------------------------------

    [Fact]
    public async Task WithoutPlus_APlanIsLookedAt_AndBeginningItLeadsToThePlusScreen()
    {
        var page = await PlanPage();
        using var paywall = new PaywallRequests();

        page.Weeks.Should().NotBeEmpty("the plans are part of the showcase");
        page.StartText.Should().Be(AppResources.WorkoutOpenWithPlus);

        await page.StartCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.PlusNeeded);
        (await _workouts.GetActivePlanAsync()).Should().BeNull();
    }

    [Fact]
    public async Task BackWithPlus_ThePlanBegins()
    {
        var page = await PlanPage();
        await page.StartCommand.ExecuteAsync(null);

        _tier.Set(WorkoutGuards.Plus);
        WeakReferenceMessenger.Default.Send(new PaywallClosedMessage());

        page.StartText.Should().Be(AppResources.WorkoutPlanStartButton);

        await page.StartCommand.ExecuteAsync(null);

        (await _workouts.GetActivePlanAsync()).Should().NotBeNull();
    }

    [Fact]
    public async Task APlanBegunInBetterDays_CanAlwaysBeLeft()
    {
        await _workouts.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], Today);
        var page = await PlanPage();
        using var paywall = new PaywallRequests();

        await page.LeaveCommand.ExecuteAsync(null);

        paywall.Reasons.Should().BeEmpty();
        (await _workouts.GetActivePlanAsync()).Should().BeNull();
    }

    [Fact]
    public async Task WhileNobodyIsAskedAboutTheTier_ThePlanBeginsAsBefore()
    {
        var page = await PlanPage(WorkoutGuards.Open());

        page.StartText.Should().Be(AppResources.WorkoutPlanStartButton);

        await page.StartCommand.ExecuteAsync(null);

        (await _workouts.GetActivePlanAsync()).Should().NotBeNull();
    }
}
