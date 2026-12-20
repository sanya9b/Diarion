using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.ViewModels;
using FluentAssertions;
using LiteDB;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>Numbers are written as the language writes them; a test that reads "61,4" says which language.</summary>
internal sealed class NumbersAs : IDisposable
{
    private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

    public NumbersAs(string culture) => CultureInfo.CurrentCulture = new CultureInfo(culture);

    public void Dispose() => CultureInfo.CurrentCulture = _previous;
}

/// <summary>What is a measurement and what is not (spec 24, step D).</summary>
public class BodyMeasurementRulesTests
{
    [Fact]
    public void A_day_is_its_number_and_back()
    {
        var day = new DateTime(2026, 12, 20);

        BodyMeasurement.KeyOf(day).Should().Be(20261220);
        BodyMeasurement.KeyOf(day.AddHours(23)).Should().Be(20261220, "the hour of a day is not part of the day");
        BodyMeasurement.DayOf(20261220).Should().Be(day);
        new BodyMeasurement { Id = 20260103 }.Date.Should().Be(new DateTime(2026, 1, 3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_field_is_a_valid_answer_and_means_not_measured(string? typed)
    {
        // The owner's word, 2026-12-20: «це не обов'язкові дані для введення».
        foreach (var metric in BodyMeasurementRules.Metrics)
        {
            BodyMeasurementRules.TryRead(typed, metric, out var value).Should().BeTrue();
            value.Should().BeNull();
        }
    }

    [Theory]
    [InlineData("61,4", 61.4)]
    [InlineData("61.4", 61.4)]
    [InlineData(" 61 ", 61)]
    [InlineData("61,44", 61.4)]
    [InlineData("61,45", 61.5)]
    [InlineData("20", 20)]
    [InlineData("400", 400)]
    public void A_weight_is_read_with_a_comma_or_a_point_and_kept_with_one_decimal(string typed, double expected)
    {
        BodyMeasurementRules.TryRead(typed, BodyMetric.Weight, out var value).Should().BeTrue();
        value.Should().BeApproximately(expected, 1e-9);
    }

    [Theory]
    [InlineData("кг")]
    [InlineData("-61")]
    [InlineData("19,9")]
    [InlineData("400,1")]
    [InlineData("6140")]
    public void What_is_not_a_weight_is_refused(string typed)
    {
        BodyMeasurementRules.TryRead(typed, BodyMetric.Weight, out var value).Should().BeFalse();
        value.Should().BeNull();
    }

    [Theory]
    [InlineData(BodyMetric.Waist)]
    [InlineData(BodyMetric.Hips)]
    [InlineData(BodyMetric.Chest)]
    public void A_girth_is_between_twenty_and_three_hundred_centimetres(BodyMetric metric)
    {
        BodyMeasurementRules.TryRead("72,5", metric, out var value).Should().BeTrue();
        value.Should().Be(72.5);

        BodyMeasurementRules.TryRead("20", metric, out _).Should().BeTrue();
        BodyMeasurementRules.TryRead("300", metric, out _).Should().BeTrue();
        BodyMeasurementRules.TryRead("19", metric, out _).Should().BeFalse();
        BodyMeasurementRules.TryRead("301", metric, out _).Should().BeFalse();
    }

    [Fact]
    public void A_number_is_written_as_the_language_writes_it_with_one_decimal_at_most()
    {
        using (new NumbersAs("uk-UA"))
        {
            BodyMeasurementRules.Format(61.4).Should().Be("61,4");
            BodyMeasurementRules.Format(72).Should().Be("72");
        }

        using (new NumbersAs("en-US"))
        {
            BodyMeasurementRules.Format(61.4).Should().Be("61.4");
        }
    }

    [Fact]
    public void Each_measured_thing_has_its_own_place()
    {
        var measurement = new BodyMeasurement();
        measurement.IsEmpty.Should().BeTrue();

        var number = 50.0;
        foreach (var metric in BodyMeasurementRules.Metrics)
        {
            BodyMeasurementRules.Set(measurement, metric, ++number);
        }

        (measurement.WeightKg, measurement.WaistCm, measurement.HipsCm, measurement.ChestCm).Should().Be((51.0, 52.0, 53.0, 54.0));
        BodyMeasurementRules.Metrics.Select(metric => BodyMeasurementRules.ValueOf(measurement, metric))
            .Should().Equal(51.0, 52.0, 53.0, 54.0);
        measurement.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void The_latest_weight_is_of_the_latest_day_that_has_one()
    {
        var measurements = new[]
        {
            new BodyMeasurement { Id = 20261201, WeightKg = 62 },
            new BodyMeasurement { Id = 20261210, WeightKg = 61.4 },
            new BodyMeasurement { Id = 20261215, WaistCm = 72 },
        };

        BodyMeasurementRules.LatestWeight(measurements).Should().Be(61.4);
        BodyMeasurementRules.LatestWeight(measurements.Skip(2)).Should().BeNull();
        BodyMeasurementRules.LatestWeight(Array.Empty<BodyMeasurement>()).Should().BeNull();
    }
}

/// <summary>The measurements in the database and the weight of the profile that follows them.</summary>
public class BodyMeasurementServiceTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 20);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly BodyMeasurementService _service;

    public BodyMeasurementServiceTests()
    {
        _profiles = new ProfileService(_db);
        _service = new BodyMeasurementService(_db, _profiles);
    }

    public void Dispose() => _db.Dispose();

    private static BodyMeasurement On(DateTime day, double? weight = null, double? waist = null, double? hips = null, double? chest = null)
        => new() { Id = BodyMeasurement.KeyOf(day), WeightKg = weight, WaistCm = waist, HipsCm = hips, ChestCm = chest };

    [Fact]
    public async Task A_measurement_with_one_field_is_a_measurement_and_comes_back_as_it_went_in()
    {
        await _service.SaveAsync(On(Day, waist: 72.5));

        var kept = await _service.GetForDayAsync(Day);
        kept.Should().NotBeNull();
        kept!.WaistCm.Should().Be(72.5);
        kept.WeightKg.Should().BeNull();
        kept.HipsCm.Should().BeNull();
        kept.ChestCm.Should().BeNull();
        kept.Date.Should().Be(Day);
    }

    [Fact]
    public async Task A_day_has_one_measurement_a_second_one_replaces_the_first()
    {
        await _service.SaveAsync(On(Day, weight: 62, waist: 73));
        await _service.SaveAsync(On(Day, weight: 61.4));

        var all = await _service.GetAllAsync();
        all.Should().ContainSingle();
        all[0].WeightKg.Should().Be(61.4);
        all[0].WaistCm.Should().BeNull("the day now says what was saved last, whole");
    }

    [Fact]
    public async Task The_history_is_the_latest_day_first()
    {
        await _service.SaveAsync(On(Day.AddDays(-7), weight: 62));
        await _service.SaveAsync(On(Day, weight: 61.4));
        await _service.SaveAsync(On(Day.AddDays(-30), weight: 63));

        (await _service.GetAllAsync()).Select(m => m.Date)
            .Should().Equal(Day, Day.AddDays(-7), Day.AddDays(-30));
    }

    [Fact]
    public async Task A_measurement_that_says_nothing_is_not_kept()
    {
        await _service.SaveAsync(On(Day));
        (await _service.GetAllAsync()).Should().BeEmpty();

        await _service.SaveAsync(On(Day, hips: 98));
        await _service.SaveAsync(On(Day));
        (await _service.GetAllAsync()).Should().BeEmpty("an emptied day is a day without a measurement");
    }

    [Fact]
    public async Task A_deleted_day_is_gone_and_the_others_stay()
    {
        await _service.SaveAsync(On(Day.AddDays(-1), chest: 90));
        await _service.SaveAsync(On(Day, chest: 91));

        await _service.DeleteAsync(Day.AddHours(9));

        (await _service.GetAllAsync()).Should().ContainSingle().Which.Date.Should().Be(Day.AddDays(-1));
        (await _service.GetForDayAsync(Day)).Should().BeNull();
    }

    [Fact]
    public async Task The_weight_of_the_profile_follows_the_latest_measured_weight()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.Name = "Марта";
        profile.Weight = 64;
        profile.Height = 168;
        await _profiles.SaveUserProfileAsync(profile);

        await _service.SaveAsync(On(Day, weight: 61.4));

        var kept = await _profiles.GetUserProfileAsync();
        kept.Weight.Should().Be(61.4, "the calorie estimate of the workouts reads the profile");
        kept.Name.Should().Be("Марта");
        kept.Height.Should().Be(168);
    }

    [Fact]
    public async Task A_weight_of_an_earlier_day_does_not_become_the_weight_of_the_profile()
    {
        await _service.SaveAsync(On(Day, weight: 61.4));
        await _service.SaveAsync(On(Day.AddDays(-40), weight: 66));

        (await _profiles.GetUserProfileAsync()).Weight.Should().Be(61.4);
    }

    [Fact]
    public async Task A_measurement_without_a_weight_leaves_the_weight_of_the_profile_alone()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.Weight = 64;
        await _profiles.SaveUserProfileAsync(profile);

        await _service.SaveAsync(On(Day, waist: 72));

        (await _profiles.GetUserProfileAsync()).Weight.Should().Be(64);
    }

    [Fact]
    public async Task With_the_latest_weight_deleted_the_profile_takes_the_one_before()
    {
        await _service.SaveAsync(On(Day.AddDays(-7), weight: 62));
        await _service.SaveAsync(On(Day, weight: 61.4));

        await _service.DeleteAsync(Day);

        (await _profiles.GetUserProfileAsync()).Weight.Should().Be(62);
    }

    [Fact]
    public async Task With_the_only_weight_deleted_the_profile_keeps_what_it_has()
    {
        // The weight of the profile may have been typed there; a deleted measurement does not erase it.
        await _service.SaveAsync(On(Day, weight: 61.4));

        await _service.DeleteAsync(Day);

        (await _profiles.GetUserProfileAsync()).Weight.Should().Be(61.4);
    }

    [Fact]
    public async Task The_day_is_the_key_of_the_document()
    {
        await _service.SaveAsync(On(Day, weight: 61.4));

        var document = _db.GetCollection<BsonDocument>(DatabaseConstants.BodyMeasurementsCollection).FindAll().Single();
        document["_id"].AsInt32.Should().Be(20261220);
        document.ContainsKey(nameof(BodyMeasurement.Date)).Should().BeFalse("the day is kept once, as the key");
        document.ContainsKey(nameof(BodyMeasurement.IsEmpty)).Should().BeFalse();
    }

    [Fact]
    public void The_collection_is_where_a_new_collection_has_to_be()
    {
        DatabaseConstants.BodyMeasurementsCollection.Should().Be("body_measurements");

        // The schema: the upgrade test reads every collection listed there.
        DatabaseSchema.Collections.Should().Contain(
            new DatabaseSchema.Collection(DatabaseConstants.BodyMeasurementsCollection, typeof(BodyMeasurement)));

        // Typed by the person's own hand, like the cycle and the weight of the profile, and not taken
        // from Apple Health: it goes into the recovery copy (the vision the owner approved, 2026-12-20).
        CloudCopyRules.LeftOutCollections.Should().NotContain(DatabaseConstants.BodyMeasurementsCollection);
        CloudCopyRules.LeftOutFields.Keys.Should().NotContain(DatabaseConstants.BodyMeasurementsCollection);
    }

    [Fact]
    public async Task The_copy_a_person_exports_carries_the_measurements()
    {
        await _service.SaveAsync(On(Day, weight: 61.4));

        var export = new ExportService(_db, new Mock<IFileSystemService>().Object, new Mock<IShareService>().Object);
        var json = await export.BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"body_measurements\":[{");
    }

    [Fact]
    public async Task Deleting_all_data_deletes_the_measurements()
    {
        await _service.SaveAsync(On(Day, weight: 61.4));

        _db.DropAllData();

        (await _service.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public void The_module_is_off_until_switched_on_and_a_profile_saved_before_it_reads_as_off()
    {
        new UserProfile().IsBodyMeasurementsEnabled.Should().BeFalse();

        var written = BsonMapper.Global.ToDocument(new UserProfile { Name = "Марта" });
        written.Remove(nameof(UserProfile.IsBodyMeasurementsEnabled));

        BsonMapper.Global.Deserialize<UserProfile>(written).IsBodyMeasurementsEnabled.Should().BeFalse();
    }
}

/// <summary>The screen: a form for one day, a chart, the history.</summary>
public class BodyMeasurementsViewModelTests : IDisposable
{
    private static readonly DateTime Today = DateTime.Today;

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly BodyMeasurementService _service;
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly NumbersAs _numbers = new("uk-UA");

    public BodyMeasurementsViewModelTests()
    {
        _profiles = new ProfileService(_db);
        _service = new BodyMeasurementService(_db, _profiles);
        TheUserAnswers(true);
    }

    public void Dispose()
    {
        _numbers.Dispose();
        _db.Dispose();
    }

    private void TheUserAnswers(bool yes) => _dialogs
        .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
        .ReturnsAsync(yes);

    private async Task<BodyMeasurementsViewModel> OpenAsync(IBodyMeasurementService? service = null)
    {
        var viewModel = new BodyMeasurementsViewModel(service ?? _service, _dialogs.Object);
        await viewModel.LoadAsync();
        return viewModel;
    }

    private Task Kept(DateTime day, double? weight = null, double? waist = null, double? hips = null, double? chest = null)
        => _service.SaveAsync(new BodyMeasurement
        {
            Id = BodyMeasurement.KeyOf(day), WeightKg = weight, WaistCm = waist, HipsCm = hips, ChestCm = chest,
        });

    private static BodyMeasurementField Field(BodyMeasurementsViewModel viewModel, BodyMetric metric)
        => viewModel.Fields.Single(f => f.Metric == metric);

    private static IEnumerable<string> Typed(BodyMeasurementsViewModel viewModel) => viewModel.Fields.Select(f => f.Text);

    [Fact]
    public async Task With_nothing_measured_the_screen_is_a_form_for_today_and_nothing_else()
    {
        var viewModel = await OpenAsync();

        viewModel.Date.Should().Be(Today);
        viewModel.MaxDate.Should().Be(Today);
        viewModel.Fields.Select(f => f.Metric).Should().Equal(BodyMetric.Weight, BodyMetric.Waist, BodyMetric.Hips, BodyMetric.Chest);
        Typed(viewModel).Should().OnlyContain(text => text == string.Empty);
        viewModel.IsDayMeasured.Should().BeFalse();
        viewModel.HasHistory.Should().BeFalse();
        viewModel.IsHistoryEmpty.Should().BeTrue();
        viewModel.HasChart.Should().BeFalse();
        viewModel.HasValidationMessage.Should().BeFalse();
    }

    [Fact]
    public async Task A_field_is_named_with_its_unit()
    {
        var viewModel = await OpenAsync();

        Field(viewModel, BodyMetric.Weight).Label.Should().Be($"{AppResources.BodyWeight}, {AppResources.BodyUnitKg}");
        Field(viewModel, BodyMetric.Hips).Label.Should().Be($"{AppResources.BodyHips}, {AppResources.BodyUnitCm}");
    }

    [Fact]
    public async Task Any_one_field_makes_a_measurement()
    {
        var viewModel = await OpenAsync();
        Field(viewModel, BodyMetric.Waist).Text = "72,5";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var kept = (await _service.GetAllAsync()).Should().ContainSingle().Subject;
        kept.Date.Should().Be(Today);
        kept.WaistCm.Should().Be(72.5);
        kept.WeightKg.Should().BeNull();

        viewModel.HasValidationMessage.Should().BeFalse();
        viewModel.IsDayMeasured.Should().BeTrue();
        var row = viewModel.History.Should().ContainSingle().Subject;
        row.Date.Should().Be(Today);
        row.ValuesText.Should().Be($"{AppResources.BodyWaist} 72,5 {AppResources.BodyUnitCm}");
        row.DateText.Should().Be(Today.ToString("d MMMM yyyy", CultureInfo.CurrentCulture));
    }

    [Fact]
    public async Task With_nothing_typed_nothing_is_saved_and_the_screen_says_so()
    {
        var viewModel = await OpenAsync();
        Field(viewModel, BodyMetric.Weight).Text = "  ";

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.ValidationMessage.Should().Be(AppResources.BodyNothingTyped);
        (await _service.GetAllAsync()).Should().BeEmpty();
        viewModel.HasHistory.Should().BeFalse();
    }

    [Fact]
    public async Task What_is_not_a_number_is_named_by_its_field_and_nothing_is_saved()
    {
        var viewModel = await OpenAsync();
        Field(viewModel, BodyMetric.Weight).Text = "61,4";
        Field(viewModel, BodyMetric.Hips).Text = "980";

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.ValidationMessage.Should().Be(string.Format(
            AppResources.BodyInvalidFormat, AppResources.BodyHips, "20", $"300 {AppResources.BodyUnitCm}"));
        (await _service.GetAllAsync()).Should().BeEmpty("a measurement is saved whole or not at all");
        Field(viewModel, BodyMetric.Hips).Text.Should().Be("980", "what was typed stays to be corrected");
    }

    [Fact]
    public async Task What_was_saved_is_shown_as_it_is_kept()
    {
        var viewModel = await OpenAsync();
        Field(viewModel, BodyMetric.Weight).Text = "61.44";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Field(viewModel, BodyMetric.Weight).Text.Should().Be("61,4");
    }

    [Fact]
    public async Task A_day_that_has_a_measurement_shows_it_and_saving_replaces_it()
    {
        await Kept(Today, weight: 62, waist: 73);
        var viewModel = await OpenAsync();

        viewModel.IsDayMeasured.Should().BeTrue();
        Typed(viewModel).Should().Equal("62", "73", string.Empty, string.Empty);

        Field(viewModel, BodyMetric.Waist).Text = string.Empty;
        Field(viewModel, BodyMetric.Weight).Text = "61,4";
        await viewModel.SaveCommand.ExecuteAsync(null);

        var kept = (await _service.GetAllAsync()).Should().ContainSingle().Subject;
        kept.WeightKg.Should().Be(61.4);
        kept.WaistCm.Should().BeNull();
    }

    [Fact]
    public async Task Another_day_with_a_measurement_fills_the_form_and_one_without_empties_it()
    {
        await Kept(Today.AddDays(-7), weight: 62);
        await Kept(Today, weight: 61.4, chest: 90);
        var viewModel = await OpenAsync();

        viewModel.Date = Today.AddDays(-7);
        viewModel.IsDayMeasured.Should().BeTrue();
        Typed(viewModel).Should().Equal("62", string.Empty, string.Empty, string.Empty);

        viewModel.Date = Today.AddDays(-3);
        viewModel.IsDayMeasured.Should().BeFalse();
        Typed(viewModel).Should().OnlyContain(text => text == string.Empty, "the numbers shown were of another day");
    }

    [Fact]
    public async Task Numbers_typed_before_the_date_was_chosen_stay()
    {
        var viewModel = await OpenAsync();
        Field(viewModel, BodyMetric.Weight).Text = "61,4";

        viewModel.Date = Today.AddDays(-1);

        Field(viewModel, BodyMetric.Weight).Text.Should().Be("61,4");
        await viewModel.SaveCommand.ExecuteAsync(null);
        (await _service.GetAllAsync()).Should().ContainSingle().Which.Date.Should().Be(Today.AddDays(-1));
    }

    [Fact]
    public async Task The_page_appearing_again_leaves_what_was_typed()
    {
        // The page appears again when the app comes back from the background.
        var viewModel = await OpenAsync();
        Field(viewModel, BodyMetric.Hips).Text = "98";

        await viewModel.LoadAsync();

        Field(viewModel, BodyMetric.Hips).Text.Should().Be("98");
    }

    [Fact]
    public async Task A_day_of_the_history_tapped_goes_into_the_form()
    {
        await Kept(Today.AddDays(-7), weight: 62, hips: 99);
        await Kept(Today, weight: 61.4);
        var viewModel = await OpenAsync();
        viewModel.History.Select(row => row.Date).Should().Equal(Today, Today.AddDays(-7));

        viewModel.ShowRowCommand.Execute(viewModel.History[1]);

        viewModel.Date.Should().Be(Today.AddDays(-7));
        viewModel.IsDayMeasured.Should().BeTrue();
        Typed(viewModel).Should().Equal("62", string.Empty, "99", string.Empty);

        // The day already in the form, tapped after its numbers were typed over: the kept ones come back.
        Field(viewModel, BodyMetric.Weight).Text = "70";
        viewModel.ShowRowCommand.Execute(viewModel.History[1]);
        Field(viewModel, BodyMetric.Weight).Text.Should().Be("62");
    }

    [Fact]
    public async Task A_measurement_is_deleted_only_after_a_yes()
    {
        await Kept(Today, weight: 61.4);
        var viewModel = await OpenAsync();

        TheUserAnswers(false);
        await viewModel.DeleteCommand.ExecuteAsync(null);
        (await _service.GetAllAsync()).Should().ContainSingle();
        viewModel.IsDayMeasured.Should().BeTrue();

        TheUserAnswers(true);
        await viewModel.DeleteCommand.ExecuteAsync(null);
        (await _service.GetAllAsync()).Should().BeEmpty();
        viewModel.IsDayMeasured.Should().BeFalse();
        viewModel.HasHistory.Should().BeFalse();
        Typed(viewModel).Should().OnlyContain(text => text == string.Empty);

        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.BodyDeleteConfirmTitle,
            string.Format(AppResources.BodyDeleteConfirmMessageFormat, Today.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)),
            AppResources.DeleteConfirmYes,
            AppResources.DeleteConfirmNo), Times.Exactly(2));
    }

    [Fact]
    public async Task A_day_without_a_measurement_has_nothing_to_delete()
    {
        var viewModel = await OpenAsync();

        await viewModel.DeleteCommand.ExecuteAsync(null);

        _dialogs.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task One_measurement_is_not_a_chart_two_are()
    {
        await Kept(Today.AddDays(-7), weight: 62.6);
        var viewModel = await OpenAsync();
        viewModel.HasChart.Should().BeFalse();
        viewModel.ChartMetrics.Should().BeEmpty();

        Field(viewModel, BodyMetric.Weight).Text = "61,4";
        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.HasChart.Should().BeTrue();
        viewModel.ChartMetrics.Should().ContainSingle().Which.Metric.Should().Be(BodyMetric.Weight);
        viewModel.ChartMetrics[0].IsSelected.Should().BeTrue();
        viewModel.ChartMetrics[0].Name.Should().Be(AppResources.BodyWeight);

        // The earliest first: the line is read from left to right.
        viewModel.ChartPoints.Select(p => p.Date).Should().Equal(Today.AddDays(-7), Today);
        viewModel.ChartPoints.Select(p => p.Valence).Should().Equal(62.6, 61.4);
        viewModel.ChartPoints.Should().OnlyContain(p => p.HasData);

        // Every point is inside the plot, with room above and below.
        viewModel.ChartMin.Should().BeLessThan(61.4);
        viewModel.ChartMax.Should().BeGreaterThan(62.6);
    }

    [Fact]
    public async Task The_chart_says_the_latest_value_and_the_difference_and_no_more()
    {
        await Kept(Today.AddDays(-7), weight: 62.6);
        await Kept(Today, weight: 61.4);
        var viewModel = await OpenAsync();
        string Day(DateTime day) => day.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);

        viewModel.ChartLatestText.Should().Be(string.Format(
            AppResources.BodyChartLatestFormat, $"61,4 {AppResources.BodyUnitKg}", Day(Today)));
        viewModel.ChartChangeText.Should().Be(string.Format(
            AppResources.BodyChartChangeFormat, Day(Today.AddDays(-7)), $"−1,2 {AppResources.BodyUnitKg}"));

        await Kept(Today, weight: 63);
        await viewModel.LoadAsync();
        viewModel.ChartChangeText.Should().Be(string.Format(
            AppResources.BodyChartChangeFormat, Day(Today.AddDays(-7)), $"+0,4 {AppResources.BodyUnitKg}"));

        await Kept(Today, weight: 62.6);
        await viewModel.LoadAsync();
        viewModel.ChartChangeText.Should().Be(string.Format(AppResources.BodyChartNoChangeFormat, Day(Today.AddDays(-7))));
        viewModel.ChartMin.Should().BeLessThan(62.6, "a flat run is a line in the middle, not on the floor");
        viewModel.ChartMax.Should().BeGreaterThan(62.6);
    }

    [Fact]
    public async Task The_chart_offers_only_what_was_measured_twice_and_shows_what_is_chosen()
    {
        await Kept(Today.AddDays(-14), weight: 63, waist: 74, hips: 99);
        await Kept(Today.AddDays(-7), waist: 73);
        await Kept(Today, weight: 61.4, waist: 72, chest: 90);
        var viewModel = await OpenAsync();

        viewModel.ChartMetrics.Select(chip => chip.Metric).Should().Equal(BodyMetric.Weight, BodyMetric.Waist);
        viewModel.ChartMetrics.Single(chip => chip.IsSelected).Metric.Should().Be(BodyMetric.Weight);
        viewModel.ChartPoints.Select(p => p.Valence).Should().Equal(63, 61.4);

        var chips = viewModel.ChartMetrics.ToList();
        viewModel.ChooseMetricCommand.Execute(viewModel.ChartMetrics[1]);

        viewModel.ChartMetrics.Should().Equal(chips, "a tap on a chip does not rebuild the row of them");
        viewModel.ChartMetrics.Single(chip => chip.IsSelected).Metric.Should().Be(BodyMetric.Waist);
        viewModel.ChartPoints.Select(p => p.Valence).Should().Equal(74, 73, 72);
        viewModel.ChartLatestText.Should().Contain(AppResources.BodyUnitCm);

        // The choice holds over a save.
        Field(viewModel, BodyMetric.Waist).Text = "71";
        await viewModel.SaveCommand.ExecuteAsync(null);
        viewModel.ChartMetrics.Single(chip => chip.IsSelected).Metric.Should().Be(BodyMetric.Waist);
        viewModel.ChartPoints.Select(p => p.Valence).Should().Equal(74, 73, 71);
    }

    [Fact]
    public async Task With_what_was_chosen_no_longer_a_line_the_chart_shows_the_first_that_is()
    {
        await Kept(Today.AddDays(-7), weight: 62, waist: 73);
        await Kept(Today, weight: 61.4, waist: 72);
        var viewModel = await OpenAsync();
        viewModel.ChooseMetricCommand.Execute(viewModel.ChartMetrics.Single(chip => chip.Metric == BodyMetric.Waist));

        Field(viewModel, BodyMetric.Waist).Text = string.Empty;
        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.ChartMetrics.Select(chip => chip.Metric).Should().Equal(BodyMetric.Weight);
        viewModel.ChartMetrics[0].IsSelected.Should().BeTrue();
        viewModel.ChartPoints.Select(p => p.Valence).Should().Equal(62, 61.4);
    }

    [Fact]
    public async Task In_a_diary_that_takes_no_changes_nothing_is_saved_or_deleted_and_the_paywall_is_asked_for()
    {
        await Kept(Today.AddDays(-1), weight: 62);
        var readOnly = new BodyMeasurementService(
            _db, _profiles, new AccessGuard(new FixedEntitlementService(AccessState.ReadOnly)));
        var viewModel = await OpenAsync(readOnly);

        var paywalls = 0;
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PaywallRequestedMessage>(listener, (_, _) => paywalls++);
        try
        {
            Field(viewModel, BodyMetric.Weight).Text = "61,4";
            await viewModel.SaveCommand.ExecuteAsync(null);

            viewModel.Date = Today.AddDays(-1);
            await viewModel.DeleteCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(listener);
        }

        paywalls.Should().Be(2);
        (await _service.GetAllAsync()).Should().ContainSingle().Which.WeightKg.Should().Be(62);
        viewModel.History.Should().ContainSingle("the history is still there to be read");
    }
}
