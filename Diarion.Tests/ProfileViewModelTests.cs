using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Widgets;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

public class ProfileViewModelTests
{
    private static ProfileViewModel Create(Mock<IProfileService> profile, Mock<INotificationService> notif, Mock<IAppLockService>? appLock = null, Mock<IShareService>? share = null)
        => Create(profile.Object, notif, appLock, share);

    private static ProfileViewModel Create(
        IProfileService profiles,
        Mock<INotificationService>? notif = null,
        Mock<IAppLockService>? appLock = null,
        Mock<IShareService>? share = null,
        Mock<IDialogService>? dialogs = null,
        Mock<ICycleReminderService>? cycle = null)
    {
        return new ProfileViewModel(
            profiles,
            new Mock<IBackupService>().Object,
            (appLock ?? new Mock<IAppLockService>()).Object,
            new Mock<IBiometricService>().Object,
            (dialogs ?? new Mock<IDialogService>()).Object,
            (notif ?? AllowingNotifications()).Object,
            new Mock<IExportService>().Object,
            new Mock<INavigationService>().Object,
            new Mock<Diarion.Diagnostics.ICrashReporter>().Object,
            (share ?? new Mock<IShareService>()).Object,
            new TourService(),
            new TourViewModel(profiles, new TourService()),
            cycle?.Object);
    }

    private static Mock<INotificationService> AllowingNotifications()
    {
        var notif = new Mock<INotificationService>();
        notif.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(true);
        return notif;
    }

    /// <summary>A profile service that hands out one object, like the mocks the older tests here use.</summary>
    private static Mock<IProfileService> Holding(UserProfile profile)
    {
        var mock = new Mock<IProfileService>();
        mock.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(profile);
        mock.Setup(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>())).Returns(Task.CompletedTask);
        return mock;
    }

    // ---- Kept as it is changed: the screen has no Save button (owner, 2026-12-12) ----

    [Fact]
    public async Task AChange_IsInTheDatabase_WithoutAnyButton()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var vm = Create(profiles);
        await vm.LoadProfileAsync();

        vm.Profile.IsFoodBlockVisible = false;
        vm.Profile.Name = "Олена";
        await vm.WhenSavedAsync();

        var kept = await profiles.GetUserProfileAsync();
        kept.IsFoodBlockVisible.Should().BeFalse();
        kept.Name.Should().Be("Олена");
    }

    [Fact]
    public async Task AChange_DoesNotPutBack_WhatAnotherScreenKeptMeanwhile()
    {
        // The object this screen holds is as old as its last appearance. The guide marks itself seen
        // and the quick menu keeps its order on profiles of their own; a whole-object save from here
        // undid both, which showed as the settings guide starting again.
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var vm = Create(profiles);
        await vm.LoadProfileAsync();

        var elsewhere = await profiles.GetUserProfileAsync();
        elsewhere.SettingsTourVersionSeen = TourService.CurrentVersion;
        elsewhere.QuickMenuOrder = new List<string> { "notes", "finance" };
        elsewhere.WorkoutLevel = Diarion.Models.Workouts.WorkoutLevel.Advanced;
        await profiles.SaveUserProfileAsync(elsewhere);

        vm.Profile.IsSleepBlockVisible = false;
        await vm.WhenSavedAsync();

        var kept = await profiles.GetUserProfileAsync();
        kept.IsSleepBlockVisible.Should().BeFalse();
        kept.SettingsTourVersionSeen.Should().Be(TourService.CurrentVersion, "the guide was seen; a switch must not unsee it");
        kept.QuickMenuOrder.Should().Equal("notes", "finance");
        kept.WorkoutLevel.Should().Be(Diarion.Models.Workouts.WorkoutLevel.Advanced);
    }

    [Fact]
    public async Task EveryFieldTheScreenEdits_ReachesTheDatabase()
    {
        foreach (var name in ProfileViewModel.EditedFieldNames)
        {
            using var db = new DatabaseContext(useInMemory: true);
            var profiles = new ProfileService(db);
            var vm = Create(profiles);
            await vm.LoadProfileAsync();

            var property = typeof(UserProfile).GetProperty(name);
            property.Should().NotBeNull($"{name} is listed as edited on the settings screen");
            var changed = AnotherValue(name, property!.GetValue(vm.Profile));

            property.SetValue(vm.Profile, changed);
            await vm.WhenSavedAsync();

            var kept = await profiles.GetUserProfileAsync();
            property.GetValue(kept).Should().Be(changed, $"{name} was changed on the settings screen");
        }
    }

    /// <summary>A value the field does not hold now and that the profile's own tidying leaves alone.</summary>
    private static object AnotherValue(string name, object? current) => name switch
    {
        nameof(UserProfile.Name) => "Олена",
        nameof(UserProfile.Gender) => GenderType.Other,
        nameof(UserProfile.BirthDate) => new DateTime(1990, 4, 2),
        nameof(UserProfile.Weight) => 61.5,
        nameof(UserProfile.Height) => 170,
        nameof(UserProfile.CycleLength) => 31,
        nameof(UserProfile.PeriodLength) => 6,
        nameof(UserProfile.CyclePausedSince) => new DateTime(2026, 11, 3),
        nameof(UserProfile.CycleReminderDaysBefore) => 4,
        nameof(UserProfile.CurrencyCode) => "EUR",
        nameof(UserProfile.DailyReminderTime) => new TimeSpan(7, 30, 0),
        nameof(UserProfile.StreakGraceDays) => 3,
        nameof(UserProfile.WidgetPrivacyLevel) => WidgetPrivacyLevel.WithText,
        _ => current is bool flag
            ? !flag
            : throw new InvalidOperationException($"No test value for {name}: add one when the screen gains a field.")
    };

    // ---- The pause of the cycle (spec 24, A2) ----

    [Fact]
    public async Task ThePauseSwitch_KeepsTheDayItWasSwitchedOn_AndForgetsItWhenSwitchedOff()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var vm = Create(profiles);
        await vm.LoadProfileAsync();
        vm.IsCyclePaused.Should().BeFalse();

        vm.IsCyclePaused = true;
        await vm.WhenSavedAsync();

        (await profiles.GetUserProfileAsync()).CyclePausedSince.Should().Be(DateTime.Today);

        vm.IsCyclePaused = false;
        await vm.WhenSavedAsync();

        (await profiles.GetUserProfileAsync()).CyclePausedSince.Should().BeNull();
    }

    [Fact]
    public async Task ThePauseSwitch_ShowsAPauseThatEndedElsewhere_WithoutWritingAnything()
    {
        // A period recorded on the home screen ended the pause; the settings screen comes back to it.
        var profile = new UserProfile { CyclePausedSince = new DateTime(2026, 11, 3) };
        var profiles = Holding(profile);
        var vm = Create(profiles.Object);
        await vm.LoadProfileAsync();
        vm.IsCyclePaused.Should().BeTrue();
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        profiles.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(new UserProfile());
        await vm.LoadProfileAsync();
        await vm.WhenSavedAsync();

        vm.IsCyclePaused.Should().BeFalse();
        told.Should().Contain(nameof(ProfileViewModel.IsCyclePaused), "the switch on screen has to move");
        profiles.Verify(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never);
    }

    // ---- The reminder of the next period (spec 24, A3) ----

    private static Mock<ICycleReminderService> CycleReminders()
    {
        var cycle = new Mock<ICycleReminderService>();
        cycle.Setup(c => c.RefreshAsync()).Returns(Task.CompletedTask);
        return cycle;
    }

    [Fact]
    public async Task SwitchingTheCycleReminderOn_AsksThePhone_KeepsIt_AndHasItPlaced()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var notif = AllowingNotifications();
        var cycle = new Mock<ICycleReminderService>();
        var keptWhenCounted = false;
        cycle.Setup(c => c.RefreshAsync())
            .Returns(async () => { keptWhenCounted = (await profiles.GetUserProfileAsync()).IsCycleReminderEnabled; });
        var vm = Create(profiles, notif, cycle: cycle);
        await vm.LoadProfileAsync();

        vm.Profile.IsCycleReminderEnabled = true;
        await vm.WhenSavedAsync();

        notif.Verify(n => n.RequestPermissionsAsync(), Times.Once);
        cycle.Verify(c => c.RefreshAsync(), Times.Once);
        keptWhenCounted.Should().BeTrue("the reminder is counted from the profile in the database, so the save comes first");
        vm.IsCycleReminderRefused.Should().BeFalse();
    }

    [Fact]
    public async Task ACycleReminderThePhoneRefuses_GoesBackOff_AndTheCardSaysWhy()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var notif = new Mock<INotificationService>();
        notif.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(false);
        var vm = Create(profiles, notif, cycle: CycleReminders());
        await vm.LoadProfileAsync();

        vm.Profile.IsCycleReminderEnabled = true;
        await vm.WhenSavedAsync();

        vm.Profile.IsCycleReminderEnabled.Should().BeFalse("a switch left on would promise a reminder that cannot arrive");
        vm.IsCycleReminderRefused.Should().BeTrue();
        vm.IsReminderRefused.Should().BeFalse("the line under the daily reminder is about another switch");
        (await profiles.GetUserProfileAsync()).IsCycleReminderEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task SwitchingTheCycleReminderOff_AsksThePhoneNothing_AndHasItTakenAway()
    {
        var notif = AllowingNotifications();
        var cycle = CycleReminders();
        var vm = Create(Holding(new UserProfile { IsCycleReminderEnabled = true }).Object, notif, cycle: cycle);
        await vm.LoadProfileAsync();

        vm.Profile.IsCycleReminderEnabled = false;
        await vm.WhenSavedAsync();

        notif.Verify(n => n.RequestPermissionsAsync(), Times.Never);
        cycle.Verify(c => c.RefreshAsync(), Times.Once);
    }

    [Theory]
    [InlineData(nameof(UserProfile.CycleReminderDaysBefore))]
    [InlineData(nameof(UserProfile.CycleLength))]
    [InlineData(nameof(UserProfile.IsMenstrualTrackingEnabled))]
    [InlineData(nameof(UserProfile.Gender))]
    [InlineData(nameof(UserProfile.BirthDate))]
    public async Task WhatMovesTheExpectedDayOrTheReminder_HasItCountedAgain(string field)
    {
        var cycle = CycleReminders();
        var vm = Create(Holding(new UserProfile()).Object, cycle: cycle);
        await vm.LoadProfileAsync();
        var property = typeof(UserProfile).GetProperty(field)!;

        property.SetValue(vm.Profile, AnotherValue(field, property.GetValue(vm.Profile)));
        await vm.WhenSavedAsync();

        cycle.Verify(c => c.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task ThePauseSwitch_HasTheCycleReminderCountedAgain()
    {
        var cycle = CycleReminders();
        var vm = Create(Holding(new UserProfile()).Object, cycle: cycle);
        await vm.LoadProfileAsync();

        vm.IsCyclePaused = true;
        await vm.WhenSavedAsync();

        cycle.Verify(c => c.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task AFieldThatIsNotAboutTheCycle_LeavesItsReminderAlone()
    {
        var cycle = CycleReminders();
        var vm = Create(Holding(new UserProfile()).Object, cycle: cycle);
        await vm.LoadProfileAsync();

        vm.Profile.IsBudgetsEnabled = !vm.Profile.IsBudgetsEnabled;
        vm.Profile.Name = "Олена";
        await vm.WhenSavedAsync();

        cycle.Verify(c => c.RefreshAsync(), Times.Never);
    }

    [Fact]
    public async Task ChangesMadeWhileAWriteIsOnItsWay_GoOutTogetherInTheNext()
    {
        var profile = new UserProfile();
        var profiles = Holding(profile);
        var firstWrite = new TaskCompletionSource();
        profiles.SetupSequence(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>()))
            .Returns(firstWrite.Task)
            .Returns(Task.CompletedTask);
        var vm = Create(profiles, AllowingNotifications());
        await vm.LoadProfileAsync();

        vm.Profile.IsMoodBlockVisible = false;
        vm.Profile.IsSleepBlockVisible = false;
        vm.Profile.IsFoodBlockVisible = false;
        vm.Profile.IsHabitsBlockVisible = false;
        firstWrite.SetResult();
        await vm.WhenSavedAsync();

        profiles.Verify(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Exactly(2),
            "one write for the first switch, one for the three pressed while it was on its way");
    }

    [Fact]
    public async Task LoadingAProfile_WritesNothing()
    {
        // Taking in what the database holds is not a choice. In particular the currency picker shows
        // the device's currency while none is chosen, and that must stay "not chosen".
        var profile = new UserProfile { Gender = GenderType.Female, BirthDate = DateTime.Today.AddYears(-30) };
        var profiles = Holding(profile);
        var vm = Create(profiles, AllowingNotifications());

        await vm.LoadProfileAsync();
        await vm.WhenSavedAsync();

        profiles.Verify(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never);
        profile.CurrencyCode.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadingTheProfile_OfAWomanWhoSwitchedTheCalendarOff_LeavesItOff()
    {
        // Choosing "female" offers the calendar by switching it on. The same code ran when the
        // screen read the profile, so the first visit of every launch switched it back on.
        var profile = new UserProfile
        {
            Gender = GenderType.Female,
            BirthDate = DateTime.Today.AddYears(-30),
            IsMenstrualTrackingEnabled = false
        };
        var vm = Create(Holding(profile), AllowingNotifications());

        await vm.LoadProfileAsync();

        vm.Profile.IsMenstrualTrackingEnabled.Should().BeFalse();
    }

    // ---- Daily reminder: placed by the switch itself, not by a Save ----

    [Fact]
    public async Task SwitchingTheReminderOn_PlacesItAtTheChosenTime()
    {
        var profile = new UserProfile { DailyReminderTime = new TimeSpan(7, 0, 0) };
        var notif = AllowingNotifications();
        var vm = Create(Holding(profile), notif);
        await vm.LoadProfileAsync();

        vm.Profile.IsDailyReminderEnabled = true;
        await vm.WhenSavedAsync();

        notif.Verify(n => n.ScheduleDailyJournalReminder(new TimeSpan(7, 0, 0)), Times.Once);
        notif.Verify(n => n.CancelDailyJournalReminder(), Times.Never);
        vm.IsReminderRefused.Should().BeFalse();
    }

    [Fact]
    public async Task SwitchingTheReminderOff_TakesItAway()
    {
        var profile = new UserProfile { IsDailyReminderEnabled = true };
        var notif = AllowingNotifications();
        var vm = Create(Holding(profile), notif);
        await vm.LoadProfileAsync();

        vm.Profile.IsDailyReminderEnabled = false;
        await vm.WhenSavedAsync();

        notif.Verify(n => n.CancelDailyJournalReminder(), Times.Once);
        notif.Verify(n => n.ScheduleDailyJournalReminder(It.IsAny<TimeSpan>()), Times.Never);
        notif.Verify(n => n.RequestPermissionsAsync(), Times.Never, "switching off asks the phone nothing");
    }

    [Fact]
    public async Task AnotherTimeOfDay_MovesTheReminder()
    {
        var profile = new UserProfile { IsDailyReminderEnabled = true };
        var notif = AllowingNotifications();
        var vm = Create(Holding(profile), notif);
        await vm.LoadProfileAsync();

        vm.Profile.DailyReminderTime = new TimeSpan(21, 15, 0);
        await vm.WhenSavedAsync();

        notif.Verify(n => n.ScheduleDailyJournalReminder(new TimeSpan(21, 15, 0)), Times.Once);
    }

    [Fact]
    public async Task AReminderThePhoneRefuses_GoesBackOff_AndTheCardSaysWhy()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var notif = new Mock<INotificationService>();
        notif.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(false);
        var vm = Create(profiles, notif);
        await vm.LoadProfileAsync();

        vm.Profile.IsDailyReminderEnabled = true;
        await vm.WhenSavedAsync();

        vm.Profile.IsDailyReminderEnabled.Should().BeFalse("a switch left on would promise a reminder that cannot arrive");
        vm.IsReminderRefused.Should().BeTrue();
        (await profiles.GetUserProfileAsync()).IsDailyReminderEnabled.Should().BeFalse();
        notif.Verify(n => n.ScheduleDailyJournalReminder(It.IsAny<TimeSpan>()), Times.Never);
    }

    [Fact]
    public async Task ASwitchThatIsNotTheReminder_LeavesTheReminderAlone()
    {
        var notif = AllowingNotifications();
        var vm = Create(Holding(new UserProfile { IsDailyReminderEnabled = true }), notif);
        await vm.LoadProfileAsync();

        vm.Profile.IsBudgetsEnabled = false;
        await vm.WhenSavedAsync();

        notif.Verify(n => n.ScheduleDailyJournalReminder(It.IsAny<TimeSpan>()), Times.Never);
        notif.Verify(n => n.CancelDailyJournalReminder(), Times.Never);
        notif.Verify(n => n.RequestPermissionsAsync(), Times.Never);
    }

    [Fact]
    public async Task DeletingAllData_TakesTheReminderAway()
    {
        // The new, empty profile has the reminder off; the one placed for the old profile went on
        // arriving every evening.
        var notif = AllowingNotifications();
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        var profiles = Holding(new UserProfile { IsDailyReminderEnabled = true });
        var vm = Create(profiles.Object, notif, dialogs: dialogs);
        await vm.LoadProfileAsync();

        await vm.ClearAllDataCommand.ExecuteAsync(null);

        profiles.Verify(p => p.ClearAllDataAsync(), Times.Once);
        notif.Verify(n => n.CancelDailyJournalReminder(), Times.Once);
    }

    [Fact]
    public async Task DeletingAllData_TakesTheCycleReminderAway()
    {
        // It was counted from periods that are deleted with everything else.
        var notif = AllowingNotifications();
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        var vm = Create(Holding(new UserProfile { IsCycleReminderEnabled = true }).Object, notif, dialogs: dialogs);
        await vm.LoadProfileAsync();

        await vm.ClearAllDataCommand.ExecuteAsync(null);

        notif.Verify(n => n.CancelCycleReminder(), Times.Once);
    }

    [Fact]
    public async Task DeletingAllData_TakesTheWorkoutRemindersAway()
    {
        // They named a workout of a plan that is deleted with everything else.
        var notif = AllowingNotifications();
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        var vm = Create(Holding(new UserProfile { IsWorkoutReminderEnabled = true }).Object, notif, dialogs: dialogs);
        await vm.LoadProfileAsync();

        await vm.ClearAllDataCommand.ExecuteAsync(null);

        notif.Verify(n => n.CancelWorkoutReminders(), Times.Once);
    }

    [Fact]
    public async Task SomeoneWhoKeepsTheirData_KeepsTheWorkoutReminders()
    {
        var notif = AllowingNotifications();
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        var vm = Create(Holding(new UserProfile { IsWorkoutReminderEnabled = true }).Object, notif, dialogs: dialogs);
        await vm.LoadProfileAsync();

        await vm.ClearAllDataCommand.ExecuteAsync(null);

        notif.Verify(n => n.CancelWorkoutReminders(), Times.Never);
    }

    [Fact]
    public async Task ShowingTheGuidesAgain_KeepsWhatAnotherScreenKeptMeanwhile()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var vm = Create(profiles);
        await vm.LoadProfileAsync();

        var elsewhere = await profiles.GetUserProfileAsync();
        elsewhere.TourVersionSeen = TourService.CurrentVersion;
        elsewhere.QuickMenuOrder = new List<string> { "notes" };
        await profiles.SaveUserProfileAsync(elsewhere);

        await vm.ReplayTourCommand.ExecuteAsync(null);

        var kept = await profiles.GetUserProfileAsync();
        kept.TourVersionSeen.Should().Be(0, "the home guide is armed again");
        kept.QuickMenuOrder.Should().Equal("notes");
    }

    [Fact]
    public async Task ChoosingFemale_WithoutABirthDate_DoesNotSwitchTheCycleOnBehindAHiddenCard()
    {
        // The auto-enable used to fire on gender alone. With the age gate, that would set the flag
        // under a card the user cannot see, and the calendar would switch itself on the day the
        // birth date is finally entered - a feature nobody chose.
        var profileMock = new Mock<IProfileService>();
        profileMock.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(new UserProfile());
        var vm = Create(profileMock, new Mock<INotificationService>());
        await vm.LoadProfileAsync();

        vm.SelectedGenderItem = vm.GenderList.Single(g => g.Value == GenderType.Female);

        vm.Profile.IsMenstrualTrackingEnabled.Should().BeFalse();
        vm.Profile.NeedsBirthDateForCycle.Should().BeTrue();
    }

    [Fact]
    public async Task ChoosingFemale_WithAnAdultBirthDate_StillOffersTheCycle()
    {
        var profileMock = new Mock<IProfileService>();
        profileMock.Setup(p => p.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { BirthDate = DateTime.Today.AddYears(-30) });
        var vm = Create(profileMock, new Mock<INotificationService>());
        await vm.LoadProfileAsync();

        vm.SelectedGenderItem = vm.GenderList.Single(g => g.Value == GenderType.Female);

        vm.Profile.IsMenstrualTrackingEnabled.Should().BeTrue();
        vm.Profile.IsCycleTrackingActive.Should().BeTrue();
    }

    [Fact]
    public async Task LoadProfile_MirrorsTheStoredBirthDateIntoThePicker()
    {
        var born = new DateTime(1991, 5, 17);
        var profileMock = new Mock<IProfileService>();
        profileMock.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(new UserProfile { BirthDate = born });
        var vm = Create(profileMock, new Mock<INotificationService>());

        await vm.LoadProfileAsync();

        vm.HasBirthDate.Should().BeTrue();
        vm.BirthDateInput.Should().Be(born);
    }

    [Fact]
    public async Task SetAndClearBirthDate_WriteThroughToTheProfile()
    {
        var profileMock = new Mock<IProfileService>();
        profileMock.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(new UserProfile());
        var vm = Create(profileMock, new Mock<INotificationService>());
        await vm.LoadProfileAsync();
        vm.HasBirthDate.Should().BeFalse();

        vm.SetBirthDateCommand.Execute(null);
        vm.HasBirthDate.Should().BeTrue();
        vm.Profile.BirthDate.Should().Be(vm.BirthDateInput.Date, "the picker opens on a real, saved value");

        vm.BirthDateInput = new DateTime(1985, 3, 3, 15, 0, 0);
        vm.Profile.BirthDate.Should().Be(new DateTime(1985, 3, 3), "the date is stored without a time of day");
        vm.Profile.IsIntimateLifeAvailable.Should().BeTrue();

        vm.ClearBirthDateCommand.Execute(null);
        vm.HasBirthDate.Should().BeFalse();
        vm.Profile.BirthDate.Should().BeNull();
        vm.Profile.IsIntimateLifeAvailable.Should().BeFalse();
    }

    // ---- Home-screen widgets (spec 20, D2) ----

    [Fact]
    public async Task WidgetPrivacy_defaults_to_counts_without_a_lock_and_button_only_with_one()
    {
        var profileMock = new Mock<IProfileService>();
        profileMock.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(new UserProfile());

        var open = Create(profileMock, new Mock<INotificationService>());
        await open.LoadProfileAsync();
        open.SelectedWidgetPrivacy!.Level.Should().Be(Diarion.Models.Widgets.WidgetPrivacyLevel.Counts);
        open.ShowsWidgetLockedHint.Should().BeFalse();

        var lockMock = new Mock<IAppLockService>();
        lockMock.SetupGet(l => l.IsLockEnabled).Returns(true);
        var locked = Create(profileMock, new Mock<INotificationService>(), lockMock);
        await locked.LoadProfileAsync();
        locked.SelectedWidgetPrivacy!.Level.Should().Be(Diarion.Models.Widgets.WidgetPrivacyLevel.ButtonOnly);
        locked.ShowsWidgetLockedHint.Should().BeTrue("the card must say why the widget is only a button");
        profileMock.Verify(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never,
            "loading the default must not write it as a choice");
    }

    [Fact]
    public async Task WidgetPrivacy_choice_is_saved_at_once_and_the_warning_follows_the_text_level()
    {
        var profile = new UserProfile();
        var profileMock = new Mock<IProfileService>();
        profileMock.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(profile);
        var vm = Create(profileMock, new Mock<INotificationService>());
        await vm.LoadProfileAsync();

        vm.SelectedWidgetPrivacy = vm.WidgetPrivacyOptions.Single(o => o.Level == Diarion.Models.Widgets.WidgetPrivacyLevel.WithText);

        profile.WidgetPrivacyLevel.Should().Be(Diarion.Models.Widgets.WidgetPrivacyLevel.WithText);
        profileMock.Verify(p => p.SaveUserProfileAsync(profile), Times.Once);
        vm.ShowsWidgetTextWarning.Should().BeTrue();
        vm.SelectedWidgetPrivacyHint.Should().NotBeNullOrWhiteSpace();

        vm.SelectedWidgetPrivacy = vm.WidgetPrivacyOptions.Single(o => o.Level == Diarion.Models.Widgets.WidgetPrivacyLevel.ButtonOnly);
        vm.ShowsWidgetTextWarning.Should().BeFalse();
        vm.ShowsWidgetLockedHint.Should().BeFalse("a chosen level is not the lock's default");
    }

    [Fact]
    public async Task ShareApp_opens_the_system_sheet_with_the_site_link()
    {
        var share = new Mock<IShareService>();
        var vm = Create(new Mock<IProfileService>(), new Mock<INotificationService>(), share: share);

        await vm.ShareAppCommand.ExecuteAsync(null);

        share.Verify(s => s.ShareLinkAsync(
            Diarion.Resources.Localization.AppResources.ShareAppTitle,
            Diarion.Resources.Localization.AppResources.ShareAppMessage,
            "https://diarion.org"), Times.Once);
    }
}
