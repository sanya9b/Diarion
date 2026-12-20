using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Statistics;
using FluentAssertions;
using Moq;
using Xunit;
using static Diarion.Tests.WorkoutSessionDoubles;

namespace Diarion.Tests;

/// <summary>The workouts tab of the statistics screen (spec 22, D9, R12).</summary>
public class WorkoutStatsViewModelTests
{
    private static readonly DateTime End = new(2026, 12, 8);

    private static StatsRange Last(int days) => new(End.AddDays(-(days - 1)), End);

    private static WorkoutStatsViewModel Build(params WorkoutSessionRecord[] sessions) =>
        new(Service(sessions), TimeProvider.System, new Mock<IWorkoutLoadService>().Object);

    [Fact]
    public async Task WithoutAWorkoutInTheWindow_TheTabIsEmpty()
    {
        var vm = Build(Done(End.AddDays(-40)), BrokenOff(End));

        await vm.LoadDataAsync(Last(30));

        vm.IsEmpty.Should().BeTrue();
        vm.IsNotEmpty.Should().BeFalse();
        vm.SessionBars.Should().BeEmpty();
        vm.MinuteBars.Should().BeEmpty();
        vm.HasRatings.Should().BeFalse();
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Workouts_AreCounted_AndTheirMinutesAdded()
    {
        var vm = Build(Done(End, 470), Done(End.AddDays(-2), 480), Done(End.AddDays(-4), 250));

        await vm.LoadDataAsync(Last(7));

        vm.IsEmpty.Should().BeFalse();
        vm.SessionsText.Should().Be("3");
        vm.MinutesText.Should().Be("20", "1200 seconds are twenty minutes");
        vm.AverageLengthText.Should().Be(string.Format(AppResources.StatsWorkoutAverageFormat, "6:40"));
    }

    [Fact]
    public async Task AWorkoutShorterThanAMinute_IsStillOneMinute_NotNone()
    {
        var shortOne = Done(End, 20);

        var vm = Build(shortOne);
        await vm.LoadDataAsync(Last(7));

        vm.MinutesText.Should().Be("1");
        vm.MinuteBars[^1].Value.Should().Be(1, "the bar says what the tile says");
        vm.MinuteBarsPeak.Should().Be(1);
    }

    [Fact]
    public async Task TheMinuteBars_AreWholeMinutes_LikeTheTileAboveThem()
    {
        // 190 seconds a session: 3 minutes and a sixth, which a bar prints as 3.
        var vm = Build(Done(End, 190), Done(End.AddDays(-1), 190));

        await vm.LoadDataAsync(Last(7));

        vm.MinutesText.Should().Be("6");
        vm.MinuteBars.Select(b => b.Value).Should().Equal(0, 0, 0, 0, 0, 3, 3);
    }

    [Fact]
    public async Task TheWeeklyAverage_IsSaidOnlyOfAWindowOfTwoWeeksOrMore()
    {
        var sessions = new[] { Done(End), Done(End.AddDays(-3)), Done(End.AddDays(-5)) };

        var week = Build(sessions);
        await week.LoadDataAsync(Last(7));
        week.PerWeekText.Should().BeEmpty();

        var fortnight = Build(sessions);
        await fortnight.LoadDataAsync(Last(14));
        fortnight.PerWeekText.Should().Be(string.Format(
            AppResources.StatsWorkoutsPerWeekFormat, 1.5.ToString("0.#", CultureInfo.CurrentCulture)));
    }

    [Fact]
    public async Task AShortWindow_IsDrawnByDay_WithTheWeekdayUnderEveryBar()
    {
        var vm = Build(Done(End, 480), Done(End, 240), Done(End.AddDays(-6), 300));

        await vm.LoadDataAsync(Last(7));

        vm.BarsCaption.Should().Be(AppResources.StatsTrendByDay);
        vm.SessionBars.Select(b => b.Value).Should().Equal(1, 0, 0, 0, 0, 0, 2);
        vm.MinuteBars.Select(b => b.Value).Should().Equal(5, 0, 0, 0, 0, 0, 12);
        vm.SessionBars.Select(b => b.Label).Should().Equal(
            Enumerable.Range(0, 7).Select(i => End.AddDays(i - 6).ToString("ddd", CultureInfo.CurrentCulture)));
        vm.MinuteBars.Select(b => b.Label).Should().Equal(vm.SessionBars.Select(b => b.Label));
        vm.SessionBarsPeak.Should().Be(2);
        vm.MinuteBarsPeak.Should().Be(12);
    }

    [Fact]
    public async Task AMonth_IsDrawnByWeek_WithTheWeeksFirstDayUnderEachBar()
    {
        var vm = Build(Done(End), Done(End.AddDays(-10)));

        await vm.LoadDataAsync(Last(30));

        vm.BarsCaption.Should().Be(AppResources.StatsTrendByWeek);
        vm.SessionBars.Should().HaveCount(5);
        vm.SessionBars.Select(b => b.Value).Should().Equal(0, 0, 0, 1, 1);
        vm.SessionBars[^1].Label.Should().Be(End.AddDays(-6).ToString("d.MM", CultureInfo.CurrentCulture));
        vm.SessionBars.Should().OnlyContain(b => b.Label.Length > 0, "five labels fit side by side");
    }

    [Fact]
    public async Task ALongRowOfBars_KeepsEverySecondLabel_AndAlwaysTheLastOne()
    {
        var vm = Build(Done(End));

        await vm.LoadDataAsync(Last(90));

        vm.SessionBars.Should().HaveCount(13);
        vm.SessionBars[^1].Label.Should().NotBeEmpty();
        vm.SessionBars[^2].Label.Should().BeEmpty();
        vm.SessionBars.Count(b => b.Label.Length > 0).Should().Be(7);
    }

    [Fact]
    public async Task AYear_IsDrawnByMonth()
    {
        var vm = Build(Done(End), Done(End.AddDays(-200)));

        await vm.LoadDataAsync(Last(365));

        vm.BarsCaption.Should().Be(AppResources.StatsTrendByMonth);
        vm.SessionBars.Sum(b => b.Value).Should().Be(2);
        vm.SessionBars[^1].Label.Should().Be(End.ToString("MMM", CultureInfo.CurrentCulture));
    }

    [Fact]
    public async Task Ratings_AreAlwaysTheThreeKindsInOrder_EachWithItsCountAndShare()
    {
        var vm = Build(
            Done(End, rating: WorkoutRating.JustRight),
            Done(End.AddDays(-1), rating: WorkoutRating.JustRight),
            Done(End.AddDays(-2), rating: WorkoutRating.JustRight),
            Done(End.AddDays(-3), rating: WorkoutRating.Hard));

        await vm.LoadDataAsync(Last(7));

        vm.HasRatings.Should().BeTrue();
        vm.Ratings.Select(r => r.Name).Should().Equal(
            WorkoutText.RatingName(WorkoutRating.Easy),
            WorkoutText.RatingName(WorkoutRating.JustRight),
            WorkoutText.RatingName(WorkoutRating.Hard));
        vm.Ratings.Select(r => r.Count).Should().Equal(0, 3, 1);
        vm.Ratings.Select(r => r.Percentage).Should().Equal(0, 0.75, 0.25);
        vm.Ratings.Select(r => r.Color).Should().OnlyHaveUniqueItems();
        vm.RatedText.Should().Be("4");
        vm.UnratedText.Should().BeEmpty("every session was rated");
        vm.HasUnratedText.Should().BeFalse();
    }

    [Fact]
    public async Task SessionsLeftWithoutARating_AreSaidBesideTheRing()
    {
        var vm = Build(Done(End, rating: WorkoutRating.Easy), Done(End.AddDays(-1)), Done(End.AddDays(-2)));

        await vm.LoadDataAsync(Last(7));

        vm.RatedText.Should().Be("1");
        vm.UnratedText.Should().Be(string.Format(AppResources.StatsWorkoutUnratedFormat, 2));
        vm.HasUnratedText.Should().BeTrue();
    }

    [Fact]
    public async Task WithNoSessionRated_ThereIsNoRing_AndNothingIsSaidAboutRatings()
    {
        var vm = Build(Done(End), Done(End.AddDays(-1)));

        await vm.LoadDataAsync(Last(7));

        vm.IsEmpty.Should().BeFalse();
        vm.HasRatings.Should().BeFalse();
        vm.RatedText.Should().BeEmpty();
        vm.UnratedText.Should().BeEmpty();
    }

    [Fact]
    public async Task OnlyTheSessionsOfTheWindow_AreAskedFor()
    {
        var service = Mock(new[] { Done(End) });
        var vm = new WorkoutStatsViewModel(service.Object, TimeProvider.System, new Mock<IWorkoutLoadService>().Object);

        // Given backwards and with times of day: the service is asked for whole days in order.
        await vm.LoadDataAsync(new StatsRange(End.AddHours(20), End.AddDays(-6).AddHours(7)));

        service.Verify(s => s.GetSessionsAsync(End.AddDays(-6), End), Times.Once);
        service.Verify(s => s.GetSessionsAsync(), Times.Never);
    }

    [Fact]
    public async Task AWindowWithoutWorkouts_ClearsWhatTheOneBeforeShowed()
    {
        var vm = Build(Done(End, rating: WorkoutRating.Hard));

        await vm.LoadDataAsync(Last(7));
        vm.IsEmpty.Should().BeFalse();

        await vm.LoadDataAsync(new StatsRange(End.AddDays(-30), End.AddDays(-20)));

        vm.IsEmpty.Should().BeTrue();
        vm.SessionBars.Should().BeEmpty();
        vm.MinuteBars.Should().BeEmpty();
        vm.Ratings.Should().BeEmpty();
        vm.HasRatings.Should().BeFalse();
        vm.PerWeekText.Should().BeEmpty();
        vm.AverageLengthText.Should().BeEmpty();
        vm.BarsCaption.Should().BeEmpty();
    }
}
