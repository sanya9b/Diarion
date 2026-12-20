using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Workouts;
using Diarion.ViewModels;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

public class MainViewModelTests
{
    private readonly Mock<IDiaryService> _diaryServiceMock;
    private readonly Mock<ITodoService> _todoServiceMock;
    private readonly Mock<IHabitService> _habitServiceMock;
    private readonly Mock<IProfileService> _profileServiceMock;
    private readonly Mock<IGuidedPromptService> _guidedPromptServiceMock;
    private readonly Mock<ICycleLogService> _cycleLogServiceMock;
    private readonly Mock<INavigationService> _navigationServiceMock;
    private readonly Mock<IDialogService> _dialogServiceMock;
    private readonly Mock<ICalendarService> _calendarServiceMock;
    private readonly Mock<IMenuConfigurationService> _menuConfigServiceMock;
    private readonly Mock<IMoodIconSetService> _moodIconSetsMock = new();
    private readonly Mock<IWorkoutService> _workoutServiceMock = new();
    private readonly Mock<Diarion.Services.Health.IHealthSyncService> _healthMock = new();
    private readonly Mock<Diarion.Services.Health.IHealthDayStore> _healthDaysMock = new();

    private readonly CalendarSectionViewModel _calendarSection;
    private readonly PlannerSectionViewModel _plannerSection;
    private readonly QuickMenuViewModel _quickMenuSection;
    private readonly HabitsSectionViewModel _habitsSection;

    public MainViewModelTests()
    {
        _diaryServiceMock = new Mock<IDiaryService>();
        _todoServiceMock = new Mock<ITodoService>();
        _habitServiceMock = new Mock<IHabitService>();
        _profileServiceMock = new Mock<IProfileService>();
        _guidedPromptServiceMock = new Mock<IGuidedPromptService>();
        _guidedPromptServiceMock.Setup(s => s.GetLibraryAsync()).ReturnsAsync(Diarion.Models.PromptLibrary.Empty);
        _cycleLogServiceMock = new Mock<ICycleLogService>();
        _navigationServiceMock = new Mock<INavigationService>();
        _dialogServiceMock = new Mock<IDialogService>();
        _calendarServiceMock = new Mock<ICalendarService>();
        _menuConfigServiceMock = new Mock<IMenuConfigurationService>();

        _todoServiceMock
            .Setup(s => s.GetTodosForDateAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<TodoItem>());

        _todoServiceMock
            .Setup(s => s.GetRecurringTasksAsync())
            .ReturnsAsync(new List<RecurringTask>());

        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile());

        _diaryServiceMock
            .Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new DiaryEntry());

        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime>());

        _calendarServiceMock
            .Setup(s => s.GenerateCalendarDays(It.IsAny<DateTime>()))
            .Returns(new List<CalendarDay>());

        _menuConfigServiceMock
            .Setup(s => s.GetDefaultMenuItems())
            .Returns(new List<QuickMenuItem>());

        _workoutServiceMock
            .Setup(s => s.GetSessionsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new List<WorkoutSessionRecord>());
        _workoutServiceMock
            .Setup(s => s.GetActivePlanAsync())
            .ReturnsAsync((WorkoutPlanStatus?)null);

        _calendarSection = new CalendarSectionViewModel(
            _calendarServiceMock.Object,
            _cycleLogServiceMock.Object,
            _profileServiceMock.Object,
            _todoServiceMock.Object,
            new Mock<IDispatcherService>().Object);

        _plannerSection = new PlannerSectionViewModel(
            _todoServiceMock.Object,
            _navigationServiceMock.Object,
            new Mock<IDialogService>().Object);

        _quickMenuSection = new QuickMenuViewModel(
            _menuConfigServiceMock.Object,
            _profileServiceMock.Object,
            _navigationServiceMock.Object);

        _habitsSection = new HabitsSectionViewModel(
            _habitServiceMock.Object,
            _dialogServiceMock.Object,
            _calendarSection,
            _navigationServiceMock.Object);
    }

    private MainViewModel CreateViewModel(
        Diarion.Services.Review.IReviewPromptService? reviewPrompt = null,
        IDiaryHabitSyncService? habitSync = null,
        PhotoStripViewModel? dayPhotos = null,
        MealPhotosViewModel? mealPhotos = null)
    {
        return new MainViewModel(
            _diaryServiceMock.Object,
            habitSync ?? new Mock<IDiaryHabitSyncService>().Object,
            _navigationServiceMock.Object,
            _dialogServiceMock.Object,
            _profileServiceMock.Object,
            _guidedPromptServiceMock.Object,
            _calendarSection,
            _plannerSection,
            _quickMenuSection,
            _habitsSection,
            new Mock<CycleStatusViewModel>(_cycleLogServiceMock.Object, _profileServiceMock.Object).Object,
            new TourViewModel(_profileServiceMock.Object, new TourService()),
            _moodIconSetsMock.Object,
            new QuickNoteViewModel(new Mock<INoteService>().Object),
            new WorkoutDayViewModel(_workoutServiceMock.Object, _navigationServiceMock.Object, TimeProvider.System),
            new HealthDayViewModel(
                _healthMock.Object,
                _healthDaysMock.Object,
                new Diarion.Services.Health.MeasuredSleep(_healthMock.Object, _healthDaysMock.Object),
                TimeProvider.System),
            reviewPrompt: reviewPrompt,
            dayPhotos: dayPhotos,
            mealPhotos: mealPhotos);
    }

    private PhotoStripViewModel DayPhotos(Mock<Diarion.Services.Photos.IPhotoService> photos)
        => new(photos.Object, new Mock<Diarion.Services.Photos.IPhotoSource>().Object, _navigationServiceMock.Object, _dialogServiceMock.Object);

    [Fact]
    public async Task LoadEntries_ReadsThePhotosOfTheDay_ForItsBlock()
    {
        var day = PhotoOwner.Day(DateTime.Today);
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { IsPhotosBlockVisible = true });
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        photos.Setup(p => p.GetAsync(day)).ReturnsAsync(new List<Photo> { new() { Owner = day.ToString(), Thumbnail = [1] } });
        var viewModel = CreateViewModel(dayPhotos: DayPhotos(photos));

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.DayPhotos!.IsVisible.Should().BeTrue();
        viewModel.DayPhotos.Photos.Should().ContainSingle();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never, "the photos are not a part of the entry");
    }

    [Fact]
    public async Task LoadEntries_WithThePhotoBlockOffAsItIsUntilSwitchedOn_ReadsNoPhotos()
    {
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        var viewModel = CreateViewModel(dayPhotos: DayPhotos(photos));

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.DayPhotos!.IsVisible.Should().BeFalse();
        photos.Verify(p => p.GetAsync(It.IsAny<PhotoOwner>()), Times.Never);
    }

    [Fact]
    public async Task AScreenBuiltWithoutPhotos_LoadsItsDayAsBefore()
    {
        var viewModel = CreateViewModel();

        await viewModel.Invoking(v => v.LoadEntriesCommand.ExecuteAsync(null)).Should().NotThrowAsync();

        viewModel.DayPhotos.Should().BeNull();
        viewModel.MealPhotos.Should().BeNull();
    }

    /// <summary>The meals' photos over a photo service that keeps whatever the camera gives.</summary>
    private MealPhotosViewModel MealPhotos(Mock<Diarion.Services.Photos.IPhotoService> photos, FakePhotoSource? camera = null)
    {
        photos.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()))
            .ReturnsAsync(new Dictionary<string, IReadOnlyList<Photo>>());
        photos.Setup(p => p.AddAsync(It.IsAny<PhotoOwner>(), It.IsAny<PreparedPhoto>()))
            .ReturnsAsync((PhotoOwner owner, PreparedPhoto picture) => new Diarion.Services.Photos.PhotoAddResult(
                Diarion.Services.Photos.PhotoAddOutcome.Added,
                new Photo { Owner = owner.ToString(), Thumbnail = picture.Thumbnail }));
        return new MealPhotosViewModel(
            photos.Object, camera ?? new FakePhotoSource(), _navigationServiceMock.Object, PhotoQuestion.Camera().Object);
    }

    [Fact]
    public async Task LoadEntries_ReadsThePhotosOfTheDaysMeals_ForTheFoodBlock()
    {
        var lunch = PhotoOwner.Meal(DateTime.Today, DayMeal.Lunch).ToString();
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        var mealPhotos = MealPhotos(photos);
        photos.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()))
            .ReturnsAsync(new Dictionary<string, IReadOnlyList<Photo>>
            {
                [lunch] = new List<Photo> { new() { Owner = lunch, Thumbnail = [1] } },
            });
        var viewModel = CreateViewModel(mealPhotos: mealPhotos);

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.MealPhotos!.Lunch.HasPhoto.Should().BeTrue();
        viewModel.MealPhotos.Dinner.HasPhoto.Should().BeFalse();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never, "reading the photos writes nothing into the day");
    }

    [Fact]
    public async Task LoadEntries_WithTheFoodBlockOff_ReadsNoMealPhotos()
    {
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { IsFoodBlockVisible = false });
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        var viewModel = CreateViewModel(mealPhotos: MealPhotos(photos));

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        photos.Verify(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()), Times.Never);
    }

    [Fact]
    public async Task APhotographedMeal_IsTickedAndTheDaySavedAtOnce()
    {
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        var viewModel = CreateViewModel(mealPhotos: MealPhotos(photos));
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        viewModel.CurrentEntry!.IsLunchDone.Should().BeFalse();

        await viewModel.MealPhotos!.Lunch.TapCommand.ExecuteAsync(null);

        viewModel.CurrentEntry.IsLunchDone.Should().BeTrue("a photographed meal is a meal that happened");
        viewModel.CurrentEntry.IsDinnerDone.Should().BeFalse();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.Is<DiaryEntry>(e => e.IsLunchDone && !e.IsDinnerDone)), Times.Once,
            "saved now, not a second later");
    }

    [Fact]
    public async Task AMealNobodyPhotographed_IsNotTickedAndNothingIsSaved()
    {
        var camera = new FakePhotoSource { Shot = () => Task.FromResult(Diarion.Services.Photos.PhotoPickResult.Nothing) };
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        var viewModel = CreateViewModel(mealPhotos: MealPhotos(photos, camera));
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        await viewModel.MealPhotos!.Lunch.TapCommand.ExecuteAsync(null);

        camera.Taken.Should().Be(1);
        viewModel.CurrentEntry!.IsLunchDone.Should().BeFalse();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task APhotoOfAMealAlreadyTicked_SavesNothingMore()
    {
        _diaryServiceMock
            .Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new DiaryEntry { IsLunchDone = true });
        var photos = new Mock<Diarion.Services.Photos.IPhotoService>();
        var viewModel = CreateViewModel(mealPhotos: MealPhotos(photos));
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        await viewModel.MealPhotos!.Lunch.TapCommand.ExecuteAsync(null);

        viewModel.MealPhotos.Lunch.HasPhoto.Should().BeTrue();
        viewModel.CurrentEntry!.IsLunchDone.Should().BeTrue();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never, "the tick was the person's own");
    }

    /// <summary>Apple Health is on and has, for every day asked, a night from 23:15 to 06:50 and 8,432 steps.</summary>
    private void HealthHasANightForEveryDay()
    {
        _healthMock.Setup(h => h.IsEnabled(It.IsAny<Diarion.Services.Health.HealthMetric>())).Returns(true);
        _healthMock.Setup(h => h.GetStepsTodayAsync(It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(3210);
        _healthDaysMock
            .Setup(d => d.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync((DateTime first, DateTime last) => Enumerable.Range(0, (last.Date - first.Date).Days + 1)
                .Select(offset => new HealthDay
                {
                    Id = HealthDay.KeyOf(first.Date.AddDays(offset)), SleepHours = 7.2,
                    SleepStartMinute = 23 * 60 + 15, SleepEndMinute = 6 * 60 + 50, Steps = 8432,
                })
                .ToArray());
    }

    [Fact]
    public async Task LoadEntries_ShowsTheNightHealthMeasured_InTheEntrysOwnFields_WithoutSavingTheDay()
    {
        // The owner's word after build 66: the beginning and the end fill in by themselves. They are
        // shown, not typed: a day that was only looked at must not become an entry (spec 23, D17).
        HealthHasANightForEveryDay();
        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        await viewModel.FlushAutoSaveAsync();

        var entry = viewModel.CurrentEntry!;
        entry.ShownSleepStart.Should().Be(new TimeSpan(23, 15, 0));
        entry.ShownSleepEnd.Should().Be(new TimeSpan(6, 50, 0));
        entry.SleepDurationText.Should().StartWith("07 ");
        entry.SleepStart.Should().BeNull();
        entry.Model.SleepStart.Should().BeNull();
        viewModel.HealthDay.Steps.Should().NotBeEmpty();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task WhenHealthIsReadLater_TheDayOnScreenGetsItsNight_WithoutBeingSaved()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        viewModel.CurrentEntry!.HasShownSleepStart.Should().BeFalse("Health is off");

        // The switch has just gone on and the first reading ended.
        HealthHasANightForEveryDay();
        _healthMock.Raise(h => h.Changed += null, EventArgs.Empty);
        await viewModel.FlushAutoSaveAsync();

        viewModel.CurrentEntry.ShownSleepStart.Should().Be(new TimeSpan(23, 15, 0));
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task ATimeTypedOverTheMeasuredOne_IsSaved()
    {
        HealthHasANightForEveryDay();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.CurrentEntry!.SleepStartTime = new TimeSpan(23, 40, 0);
        await viewModel.FlushAutoSaveAsync();

        _diaryServiceMock.Verify(
            s => s.SaveEntryAsync(It.Is<DiaryEntry>(e => e.SleepStart == new TimeSpan(23, 40, 0) && e.SleepEnd == null)),
            Times.Once);
    }

    [Fact]
    public async Task LoadEntries_ReadsTheWorkoutsOfTheDay_ForItsBlock()
    {
        var day = DateTime.Today;
        _workoutServiceMock
            .Setup(s => s.GetSessionsAsync(day, day))
            .ReturnsAsync(new List<WorkoutSessionRecord>
            {
                new()
                {
                    WorkoutId = "easy-start", Date = day, StartedAt = day.AddHours(7), ActiveSeconds = 350,
                    ExercisesDone = 9, ExercisesPlanned = 9, Outcome = WorkoutOutcome.Completed
                }
            });
        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.WorkoutDay.IsVisible.Should().BeTrue();
        viewModel.WorkoutDay.Sessions.Should().ContainSingle();
    }

    [Fact]
    public async Task LoadEntries_WithTheWorkoutBlockSwitchedOff_ReadsNoWorkouts()
    {
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { IsWorkoutBlockVisible = false });
        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.WorkoutDay.IsVisible.Should().BeFalse();
        _workoutServiceMock.Verify(s => s.GetSessionsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()), Times.Never);
        _workoutServiceMock.Verify(s => s.GetActivePlanAsync(), Times.Never);
    }

    [Fact]
    public void StreakTile_FollowsTheDiarySave()
    {
        // The autosave announces the write; the tile must move then, not on the next visit to the screen.
        var viewModel = CreateViewModel();
        _diaryServiceMock.Setup(s => s.GetCurrentStreakAsync()).ReturnsAsync(new StreakResult(5, 1));

        WeakReferenceMessenger.Default.Send(new DocumentChangedMessage(DocumentKind.Diary, Guid.NewGuid().ToString()));

        viewModel.CurrentStreak.Should().Be(5);
        viewModel.IsStreakVisible.Should().BeTrue();
        viewModel.IsStreakHeldByGrace.Should().BeTrue("one of the five days was forgiven");
        viewModel.StreakAccessibleText.Should().Contain("5");
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(99, false)]
    [InlineData(120, true)]
    public void StreakTile_ShowsAnyLength_AndShrinksTheNumberFromThreeDigits(int days, bool isLong)
    {
        var viewModel = CreateViewModel();
        _diaryServiceMock.Setup(s => s.GetCurrentStreakAsync()).ReturnsAsync(new StreakResult(days, 0));

        WeakReferenceMessenger.Default.Send(new DocumentChangedMessage(DocumentKind.Diary, Guid.NewGuid().ToString()));

        viewModel.CurrentStreak.Should().Be(days, "the tile has no ceiling at 14 or anywhere else");
        viewModel.IsStreakLong.Should().Be(isLong);
    }

    [Fact]
    public void StreakTile_DrawsTheSeason()
    {
        var viewModel = CreateViewModel();

        viewModel.StreakSeason.Should().Be(SeasonCalendar.Of(DateTime.Today));
        viewModel.StreakIcon.Should().BeOfType<Microsoft.Maui.Controls.Shapes.PathGeometry>()
            .Which.Figures.Should().NotBeEmpty();

        var raised = new List<string>();
        viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? string.Empty);
        viewModel.StreakSeason = viewModel.StreakSeason == Season.Winter ? Season.Summer : Season.Winter;
        raised.Should().Contain(nameof(MainViewModel.StreakIcon));
    }

    [Fact]
    public void StreakTile_IgnoresNotes()
    {
        // Notes never count toward the streak, so saving one has nothing to recount.
        var viewModel = CreateViewModel();
        _diaryServiceMock.Setup(s => s.GetCurrentStreakAsync()).ReturnsAsync(new StreakResult(9, 0));

        WeakReferenceMessenger.Default.Send(new DocumentChangedMessage(DocumentKind.Note, Guid.NewGuid().ToString()));

        viewModel.CurrentStreak.Should().Be(0);
    }

    [Fact]
    public async Task StreakTile_OpensStatistics()
    {
        var viewModel = CreateViewModel();

        await viewModel.OpenStatisticsCommand.ExecuteAsync(null);

        _navigationServiceMock.Verify(n => n.NavigateToAsync("//StatisticsPage", null), Times.Once);
    }

    [Fact]
    public void SwitchModes_ChangesPropertiesCorrectly()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Act - Switch to Planner
        viewModel.SwitchToPlannerModeCommand.Execute(null);

        // Assert
        viewModel.IsPlannerMode.Should().BeTrue();
        viewModel.IsDiaryMode.Should().BeFalse();

        // Act - Switch back to Diary
        viewModel.SwitchToDiaryModeCommand.Execute(null);

        // Assert
        viewModel.IsPlannerMode.Should().BeFalse();
        viewModel.IsDiaryMode.Should().BeTrue();
    }

    [Fact]
    public async Task LoadEntries_WithCycleTrackingOn_DoesNotPersistAnUntouchedDay()
    {
        // Regression: LoadEntriesForDateAsync used to clear IsBusy before LoadDayContentAsync assigned
        // CurrentEntry.CycleDay, so the autosave guard was already down and browsing any day wrote a row
        // containing nothing but Date and CycleDay. Those rows then counted towards the diary streak.
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { Gender = GenderType.Female, IsMenstrualTrackingEnabled = true, BirthDate = new DateTime(1990, 1, 1) });
        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-14) });

        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        await viewModel.FlushAutoSaveAsync();

        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task LoadEntries_WithCycleTrackingOn_GivesTheEntryItsCycleDay()
    {
        // The health block renders this number, so it has to reach the entry the day screen is showing.
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { Gender = GenderType.Female, IsMenstrualTrackingEnabled = true, BirthDate = new DateTime(1990, 1, 1) });
        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-14) });

        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.CurrentEntry!.CycleDay.Should().Be("15");
        viewModel.CurrentEntry.HasCycleDay.Should().BeTrue();
    }

    [Fact]
    public async Task RefreshCycleDay_AfterRecordingOnThisScreen_UpdatesTheDayWithoutSavingIt()
    {
        // Recording a period moved from its own page to a panel on this screen, so nothing reloads the
        // day afterwards: the recount has to happen in place, and must not write an untouched day.
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { Gender = GenderType.Female, IsMenstrualTrackingEnabled = true, BirthDate = new DateTime(1990, 1, 1) });
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        viewModel.CurrentEntry!.HasCycleDay.Should().BeFalse("nothing is recorded yet");

        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today });
        await viewModel.RefreshCycleDayAsync();
        await viewModel.FlushAutoSaveAsync();

        viewModel.CurrentEntry.CycleDay.Should().Be("1");
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task LoadEntries_OnTodayWithAPeriodDueSoon_GivesTheEntryTheWordsWithoutSavingIt()
    {
        // The health block shows the line from a week before the expected day (spec 24, A1). It is
        // counted, not typed, and is no part of the entry: showing it must not write an untouched day.
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { Gender = GenderType.Female, IsMenstrualTrackingEnabled = true, BirthDate = new DateTime(1990, 1, 1) });
        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-25) });

        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        await viewModel.FlushAutoSaveAsync();

        viewModel.CurrentEntry!.CycleOutlook.Should().Be(
            string.Format(System.Globalization.CultureInfo.CurrentCulture,
                Diarion.Resources.Localization.AppResources.CycleOutlookInDaysFormat, 3));
        viewModel.CurrentEntry.HasCycleOutlook.Should().BeTrue();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task LoadEntries_OnPause_GivesTheEntryNeitherTheDayNorTheWords()
    {
        // The pause (spec 24, A2): three days before the expected day the block would say "in ~3 days"
        // over "cycle day 26"; on pause it says neither, and the drop button stays.
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile
            {
                Gender = GenderType.Female,
                IsMenstrualTrackingEnabled = true,
                BirthDate = new DateTime(1990, 1, 1),
                CyclePausedSince = DateTime.Today.AddDays(-1)
            });
        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-25) });

        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        await viewModel.FlushAutoSaveAsync();

        viewModel.CycleStatusSection.IsVisible.Should().BeTrue();
        viewModel.CurrentEntry!.HasCycleOutlook.Should().BeFalse();
        viewModel.CurrentEntry.HasCycleDay.Should().BeFalse();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task RefreshCycleDay_AfterRecordingTheExpectedPeriod_TakesTheWordsAway()
    {
        // "Expected today" is answered by recording it in the panel on this same screen; the line has
        // to go at once, with no page to come back from, and still without writing the day.
        _profileServiceMock
            .Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { Gender = GenderType.Female, IsMenstrualTrackingEnabled = true, BirthDate = new DateTime(1990, 1, 1) });
        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-28) });
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        viewModel.CurrentEntry!.CycleOutlook.Should().Be(Diarion.Resources.Localization.AppResources.CycleOutlookToday);

        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-28), DateTime.Today });
        await viewModel.RefreshCycleDayAsync();
        await viewModel.FlushAutoSaveAsync();

        viewModel.CurrentEntry.HasCycleOutlook.Should().BeFalse();
        viewModel.CurrentEntry.CycleDay.Should().Be("1");
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task LoadEntries_WithCycleTrackingOff_SaysNothingAboutTheNextPeriod()
    {
        // The same history, tracking off: neither the number nor the words may reach the entry.
        _cycleLogServiceMock
            .Setup(s => s.GetMarkedDatesAsync())
            .ReturnsAsync(new List<DateTime> { DateTime.Today.AddDays(-25) });

        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.CurrentEntry!.HasCycleOutlook.Should().BeFalse();
    }

    [Fact]
    public async Task LoadEntries_DrawsTheFacesInTheSetChosenInSettings()
    {
        _moodIconSetsMock.Setup(s => s.Current).Returns(MoodIconSet.Plants);
        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.CurrentEntry!.IconSet.Should().Be(MoodIconSet.Plants);
        viewModel.CurrentEntry.Quadrants.Should().OnlyContain(face => face.IconSet == MoodIconSet.Plants);
    }

    [Fact]
    public async Task ChangingTheIconSet_RedrawsTheOpenDay_WithoutSavingIt()
    {
        // The set is how this phone shows the diary, not part of the day: switching it in settings
        // must not write an untouched day, the way opening a bubble must not.
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        WeakReferenceMessenger.Default.Send(new MoodIconSetChangedMessage(MoodIconSet.Weather));
        await viewModel.FlushAutoSaveAsync();

        viewModel.CurrentEntry!.Quadrants.Should().OnlyContain(face => face.IconSet == MoodIconSet.Weather);
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task LoadEntries_WithCycleTrackingOff_LeavesNoCycleDayBehind()
    {
        // A number stored while tracking was on must not keep showing after it is switched off.
        _diaryServiceMock
            .Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new DiaryEntry { CycleDay = "15" });

        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.CurrentEntry!.HasCycleDay.Should().BeFalse();
    }

    [Fact]
    public async Task ChangingAnHourlyMood_IsPersisted()
    {
        // The hour slots are their own view-models, so MainViewModel has to subscribe to each of them
        // the way it does for habits — otherwise editing an hour never reaches autosave.
        var saved = new List<DiaryEntry>();
        _diaryServiceMock
            .Setup(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()))
            .Callback<DiaryEntry>(e => saved.Add(e))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        // Sad day scalar and an Angry hour are both negative, so the guided prompt keeps its category
        // and does not fire a property change of its own — the hour edit is the only thing that can
        // reach autosave here.
        var entry = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 1, 10), Emotion = Emotion.Sad });
        viewModel.CurrentEntry = entry;
        var promptBefore = entry.PromptResourceKey;

        entry.SelectHourCommand.Execute(entry.HourlyMood.Single(h => h.Hour == 14));
        entry.SelectEmotionCommand.Execute(Emotion.Angry);
        await viewModel.FlushAutoSaveAsync();

        entry.PromptResourceKey.Should().Be(promptBefore, "guard: this test must not be saved by a prompt change");

        saved.Should().ContainSingle();
        saved[0].HourlyMood.Should().ContainSingle(h => h.Hour == 14 && h.Mood == Emotion.Angry);
    }

    [Fact]
    public async Task FlushAutoSaveAsync_PersistsPendingEditsOfCurrentEntry()
    {
        // Arrange
        var saved = new List<DiaryEntry>();
        _diaryServiceMock
            .Setup(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()))
            .Callback<DiaryEntry>(e => saved.Add(e))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        var entry = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 1, 10) });
        viewModel.CurrentEntry = entry;

        // Act - editing the entry schedules a debounced autosave; flush persists it immediately.
        entry.SleepQuality = 7;
        await viewModel.FlushAutoSaveAsync();

        // Assert
        saved.Should().ContainSingle();
        saved[0].SleepQuality.Should().Be(7);
    }

    [Fact]
    public async Task PendingSave_TargetsTheEditedEntry_NotTheEntrySwitchedToAfterwards()
    {
        // Regression for the autosave data-loss bug: editing day A then switching to day B
        // within the debounce window must still persist day A's edits (the debounced save
        // captured entry A), not silently re-save day B.
        var saved = new List<DiaryEntry>();
        _diaryServiceMock
            .Setup(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()))
            .Callback<DiaryEntry>(e => saved.Add(e))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        var entryA = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 1, 10) });
        var entryB = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 1, 11) });

        // Open day A and edit it -> schedules a debounced save bound to entry A.
        viewModel.CurrentEntry = entryA;
        entryA.SleepQuality = 5;

        // Switch the current entry to day B before the debounce fires.
        viewModel.CurrentEntry = entryB;

        // Flush now: the pending save must persist day A's edit, not day B.
        await viewModel.FlushAutoSaveAsync();

        // Assert
        saved.Should().ContainSingle();
        saved[0].Date.Date.Should().Be(new DateTime(2026, 1, 10));
        saved[0].SleepQuality.Should().Be(5);
    }

    // ---- A habit ticked by a workout (spec 22; the owner's word, 2026-12-12) ----------

    private static readonly Guid Activity = Guid.Parse("0d6f3f0e-8a55-4d0c-9a53-2f1f8d0c7a11");

    private static DiaryEntry ADayWithTheActivityHabit(DateTime day) => new()
    {
        Date = day,
        HabitsList = { new HabitItem { HabitId = Activity, Name = "Physical activity" } },
    };

    /// <summary>Every day asked for has the habit, not ticked.</summary>
    private void EveryDayHasTheActivityHabit() => _diaryServiceMock
        .Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
        .ReturnsAsync((DateTime day) => ADayWithTheActivityHabit(day));

    /// <summary>What a workout that counts asks of whoever holds the day open.</summary>
    private static HabitTickRequestedMessage AskForTheTick(DateTime day, double minutes = 0)
    {
        var request = new HabitTickRequestedMessage(day, Activity, minutes);
        WeakReferenceMessenger.Default.Send(request);
        return request;
    }

    [Fact]
    public async Task ATickAskedForTheDayOnScreen_GoesIntoTheEntryTheScreenHolds_AndIsSavedAtOnce()
    {
        EveryDayHasTheActivityHabit();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        var held = viewModel.CurrentEntry!;

        var request = AskForTheTick(_calendarSection.GetSelectedDate());

        request.Taken.Should().NotBeNull();
        (await request.Taken!).Should().BeTrue();
        viewModel.CurrentEntry.Should().BeSameAs(held);
        held.Habits.Single().IsCompleted.Should().BeTrue();
        // One save, and of the very entry on screen: a second copy of the day must not appear.
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Once);
        _diaryServiceMock.Verify(
            s => s.SaveEntryAsync(It.Is<DiaryEntry>(e => ReferenceEquals(e, held.Model) && e.HabitsList.Single().IsCompleted)),
            Times.Once);
    }

    [Fact]
    public async Task MinutesAskedForAHabitCountedInMinutes_GoIntoTheDayOnScreen_AndTheTickFollowsTheGoal()
    {
        _diaryServiceMock
            .Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
            .ReturnsAsync((DateTime day) => new DiaryEntry
            {
                Date = day,
                HabitsList =
                {
                    new HabitItem
                    {
                        HabitId = Activity, Name = "Physical activity",
                        Measure = new HabitMeasure { Unit = "хв", DailyGoal = 30, Step = 5 },
                    },
                },
            });
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        var day = _calendarSection.GetSelectedDate();

        (await AskForTheTick(day, minutes: 12).Taken!).Should().BeTrue();

        var habit = viewModel.CurrentEntry!.Habits.Single();
        habit.Amount.Should().Be(12);
        habit.IsCompleted.Should().BeFalse("twelve minutes of thirty: the goal decides");

        (await AskForTheTick(day, minutes: 20).Taken!).Should().BeTrue();

        habit.Amount.Should().Be(32);
        habit.IsCompleted.Should().BeTrue();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ATickAskedForADayAlreadyTicked_IsTaken_AndSavesNothing()
    {
        EveryDayHasTheActivityHabit();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        var day = _calendarSection.GetSelectedDate();
        await AskForTheTick(day).Taken!;

        (await AskForTheTick(day).Taken!).Should().BeTrue();

        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Once);
    }

    [Fact]
    public async Task ATickAskedForAnotherDay_IsNotTaken_AndTheDayOnScreenIsLeftAlone()
    {
        EveryDayHasTheActivityHabit();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        var request = AskForTheTick(_calendarSection.GetSelectedDate().AddDays(-1));

        (await request.Taken!).Should().BeFalse();
        viewModel.CurrentEntry!.Habits.Single().IsCompleted.Should().BeFalse();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task ATickAskedWhileTheDayIsBeingOpened_WaitsForTheDay_AndGoesIntoTheEntryThatWasRead()
    {
        EveryDayHasTheActivityHabit();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        var day = _calendarSection.GetSelectedDate();
        // The day is opened again and the diary takes its time: the screen is busy meanwhile.
        var reading = new TaskCompletionSource<DiaryEntry>();
        _diaryServiceMock.Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>())).Returns(reading.Task);
        var opening = viewModel.LoadEntriesCommand.ExecuteAsync(null);

        var request = AskForTheTick(day);
        request.Taken!.IsCompleted.Should().BeFalse("the entry on screen is about to be replaced");

        var read = ADayWithTheActivityHabit(day);
        reading.SetResult(read);
        await opening;

        (await request.Taken).Should().BeTrue();
        viewModel.CurrentEntry!.Model.Should().BeSameAs(read);
        read.HabitsList.Single().IsCompleted.Should().BeTrue();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(read), Times.Once);
    }

    [Fact]
    public async Task ATickPutInByAWorkout_AsksForNoRating_WhileOneMadeByHandStillDoes()
    {
        EveryDayHasTheActivityHabit();
        var rating = new Mock<Diarion.Services.Review.IReviewPromptService>();
        rating.Setup(r => r.MaybeRequestAsync()).Returns(Task.CompletedTask);
        var viewModel = CreateViewModel(rating.Object);
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        await AskForTheTick(_calendarSection.GetSelectedDate()).Taken!;
        rating.Verify(r => r.MaybeRequestAsync(), Times.Never);

        viewModel.CurrentEntry!.Habits.Single().IsCompleted = false;
        await viewModel.FlushAutoSaveAsync();
        rating.Verify(r => r.MaybeRequestAsync(), Times.Once);
    }

    [Fact]
    public async Task AScreenLeftFromBeforeTheShellWasBuiltAnew_DoesNotAnswerForTheDay()
    {
        EveryDayHasTheActivityHabit();
        var before = CreateViewModel();
        await before.LoadEntriesCommand.ExecuteAsync(null);
        // The language was changed: the shell and its home screen were made anew.
        var onShow = CreateViewModel();
        await onShow.LoadEntriesCommand.ExecuteAsync(null);

        var request = AskForTheTick(_calendarSection.GetSelectedDate());

        (await request.Taken!).Should().BeTrue();
        onShow.CurrentEntry!.Habits.Single().IsCompleted.Should().BeTrue();
        before.CurrentEntry!.Habits.Single().IsCompleted.Should().BeFalse("its copy of the day is an old one and must not be written");
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Once);
    }

    private static DiaryEntry ADayWithTheHabitTicked(DateTime day)
    {
        var entry = ADayWithTheActivityHabit(day);
        entry.HabitsList.Single().IsCompleted = true;
        return entry;
    }

    private static bool Shows(MainViewModel viewModel, DiaryEntry entry) =>
        SpinWait.SpinUntil(() => ReferenceEquals(viewModel.CurrentEntry?.Model, entry), TimeSpan.FromSeconds(5));

    [Fact]
    public async Task ADayTickedPastTheScreen_IsReadAgain_WhenItIsTheDayOnScreen()
    {
        EveryDayHasTheActivityHabit();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        var day = _calendarSection.GetSelectedDate();
        var stored = ADayWithTheHabitTicked(day);
        _diaryServiceMock.Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>())).ReturnsAsync(stored);

        WeakReferenceMessenger.Default.Send(new DayEntryChangedElsewhereMessage(day));

        Shows(viewModel, stored).Should().BeTrue();
        viewModel.CurrentEntry!.Habits.Single().IsCompleted.Should().BeTrue();
        await viewModel.FlushAutoSaveAsync();
        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task ADayTickedPastTheScreen_WhileTheScreenWasOpeningIt_IsReadAgainOnceItIsOpen()
    {
        // The app starts while the watch delivers a session: the screen reads the day, the tick is
        // written, and only then does the screen finish opening what it read.
        var viewModel = CreateViewModel();
        var day = _calendarSection.GetSelectedDate();
        var readBefore = ADayWithTheActivityHabit(day);
        var stored = ADayWithTheHabitTicked(day);
        var reading = new TaskCompletionSource<DiaryEntry>();
        _diaryServiceMock.SetupSequence(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
            .Returns(reading.Task)
            .ReturnsAsync(stored);
        var opening = viewModel.LoadEntriesCommand.ExecuteAsync(null);

        WeakReferenceMessenger.Default.Send(new DayEntryChangedElsewhereMessage(day));
        reading.SetResult(readBefore);
        await opening;

        Shows(viewModel, stored).Should().BeTrue();
        viewModel.CurrentEntry!.Habits.Single().IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task ADayTickedPastTheScreen_IsNotRead_WhenAnotherDayIsOnScreen()
    {
        EveryDayHasTheActivityHabit();
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        var held = viewModel.CurrentEntry;
        _diaryServiceMock.Invocations.Clear();

        WeakReferenceMessenger.Default.Send(
            new DayEntryChangedElsewhereMessage(_calendarSection.GetSelectedDate().AddDays(-1)));

        _diaryServiceMock.Verify(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()), Times.Never);
        viewModel.CurrentEntry.Should().BeSameAs(held);
    }

    // --- Counted habits (spec 24, step C) ---

    private void TheDayHasACountedHabit(double? amount = null) =>
        _diaryServiceMock
            .Setup(s => s.GetEntryForDateAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new DiaryEntry
            {
                HabitsList =
                {
                    new HabitItem
                    {
                        HabitId = Guid.NewGuid(),
                        Name = "Water",
                        Amount = amount,
                        Measure = new HabitMeasure { Unit = "ml", DailyGoal = 2000, Step = 250 },
                    },
                },
            });

    [Fact]
    public async Task ThePlusButtonOfACountedHabit_SavesTheDayWithItsAmount()
    {
        TheDayHasACountedHabit(amount: 1750);
        var viewModel = CreateViewModel();
        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        viewModel.CurrentEntry!.Habits.Single().AddStepCommand.Execute(null);
        await viewModel.FlushAutoSaveAsync();

        _diaryServiceMock.Verify(
            s => s.SaveEntryAsync(It.Is<DiaryEntry>(e =>
                e.HabitsList.Single().Amount == 2000 && e.HabitsList.Single().IsCompleted)),
            Times.Once);
    }

    [Fact]
    public async Task OpeningADayWithACountedHabit_SavesNothing()
    {
        TheDayHasACountedHabit(amount: 750);
        var viewModel = CreateViewModel();

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);
        await viewModel.FlushAutoSaveAsync();

        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Never);
    }

    [Fact]
    public async Task ADayJudgedAgainAgainstAnEditedGoal_IsStoredWhenItIsOpened()
    {
        // The sync says the tick of the day came out different: statistics and widgets read the stored one.
        TheDayHasACountedHabit(amount: 1600);
        var sync = new Mock<IDiaryHabitSyncService>();
        sync.Setup(s => s.SyncHabitsForEntryAsync(It.IsAny<DiaryEntry>())).ReturnsAsync(true);
        var viewModel = CreateViewModel(habitSync: sync.Object);

        await viewModel.LoadEntriesCommand.ExecuteAsync(null);

        _diaryServiceMock.Verify(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()), Times.Once);
    }

    [Fact]
    public async Task ADayJudgedAgain_InADiaryThatTakesNoChanges_OpensQuietly()
    {
        TheDayHasACountedHabit(amount: 1600);
        _diaryServiceMock
            .Setup(s => s.SaveEntryAsync(It.IsAny<DiaryEntry>()))
            .ThrowsAsync(new Diarion.Services.Store.ReadOnlyAccessException());
        var sync = new Mock<IDiaryHabitSyncService>();
        sync.Setup(s => s.SyncHabitsForEntryAsync(It.IsAny<DiaryEntry>())).ReturnsAsync(true);
        var paywalls = 0;
        var listener = new object();
        CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default
            .Register<Diarion.Messages.PaywallRequestedMessage>(listener, (_, _) => paywalls++);
        try
        {
            var viewModel = CreateViewModel(habitSync: sync.Object);

            await viewModel.LoadEntriesCommand.ExecuteAsync(null);

            viewModel.CurrentEntry.Should().NotBeNull();
            paywalls.Should().Be(0, "nobody asked for a write: opening a day must not raise the paywall");
        }
        finally
        {
            CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default.UnregisterAll(listener);
        }
    }
}
