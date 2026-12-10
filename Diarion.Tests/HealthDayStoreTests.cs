using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Health;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The days Apple Health gave, as the database keeps them (spec 23, R4): a row per day, a period
/// made to say what Health says now, one metric never disturbing the other.
/// </summary>
public class HealthDayStoreTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 1);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly HealthDayStore _store;

    public HealthDayStoreTests()
    {
        _store = new HealthDayStore(_db);
    }

    public void Dispose() => _db.Dispose();

    private static Dictionary<DateTime, double> Values(params (int Offset, double Value)[] days) =>
        days.ToDictionary(d => Day.AddDays(d.Offset), d => d.Value);

    private Task<IReadOnlyList<HealthDay>> All() => _store.GetRangeAsync(Day.AddDays(-400), Day.AddDays(400));

    [Fact]
    public void TheKeyOfADay_IsItsDateAsANumber_AndReadsBackAsTheSameDay()
    {
        HealthDay.KeyOf(new DateTime(2026, 12, 1, 23, 59, 0)).Should().Be(20261201);
        HealthDay.DayOf(HealthDay.KeyOf(new DateTime(2028, 2, 29))).Should().Be(new DateTime(2028, 2, 29));
        new HealthDay { Id = 20270105 }.Date.Should().Be(new DateTime(2027, 1, 5));
    }

    [Fact]
    public async Task WhatWasWritten_ReadsBackOldestFirst_WithinThePeriodAsked()
    {
        await _store.ReplaceAsync(HealthMetric.Sleep, Day, Day.AddDays(3), Values((3, 6.5), (0, 7.25), (2, 8)));

        var rows = await _store.GetRangeAsync(Day, Day.AddDays(2));

        rows.Select(r => r.Date).Should().Equal(Day, Day.AddDays(2));
        rows.Select(r => r.SleepHours).Should().Equal(7.25, 8);
        rows.Should().OnlyContain(r => r.Steps == null);
    }

    [Fact]
    public async Task OneMetric_DoesNotDisturbTheOther()
    {
        await _store.ReplaceAsync(HealthMetric.Sleep, Day, Day.AddDays(1), Values((0, 7), (1, 8)));
        await _store.ReplaceAsync(HealthMetric.Steps, Day, Day.AddDays(1), Values((0, 9000.4)));

        var rows = await All();

        rows.Should().HaveCount(2);
        rows[0].SleepHours.Should().Be(7);
        rows[0].Steps.Should().Be(9000);
        rows[1].SleepHours.Should().Be(8);
        rows[1].Steps.Should().BeNull();
    }

    [Fact]
    public async Task ADayOfThePeriodThatHealthNoLongerHas_LosesItsValue_AndAnEmptyRowIsGone()
    {
        await _store.ReplaceAsync(HealthMetric.Sleep, Day, Day.AddDays(2), Values((0, 7), (1, 8), (2, 6)));
        await _store.ReplaceAsync(HealthMetric.Steps, Day, Day, Values((0, 5000)));

        await _store.ReplaceAsync(HealthMetric.Sleep, Day, Day.AddDays(1), Values((1, 8.5)));

        var rows = await All();
        rows.Select(r => r.Date).Should().Equal(Day, Day.AddDays(1), Day.AddDays(2));
        rows[0].SleepHours.Should().BeNull("Health has no night for that day any more");
        rows[0].Steps.Should().Be(5000, "the steps of the same day are another metric");
        rows[1].SleepHours.Should().Be(8.5);
        rows[2].SleepHours.Should().Be(6, "the day is outside the period that was read again");

        await _store.ReplaceAsync(HealthMetric.Steps, Day, Day, Values());
        (await All()).Select(r => r.Date).Should().Equal(Day.AddDays(1), Day.AddDays(2));
    }

    [Fact]
    public async Task Clearing_ForgetsOneMetric_AndKeepsTheOther()
    {
        await _store.ReplaceAsync(HealthMetric.Sleep, Day, Day.AddDays(1), Values((0, 7), (1, 8)));
        await _store.ReplaceAsync(HealthMetric.Steps, Day, Day, Values((0, 5000)));

        await _store.ClearAsync(HealthMetric.Sleep);

        var rows = await All();
        rows.Should().ContainSingle();
        rows[0].Date.Should().Be(Day);
        rows[0].SleepHours.Should().BeNull();
        rows[0].Steps.Should().Be(5000);

        await _store.ClearAsync(HealthMetric.Steps);
        (await All()).Should().BeEmpty();
        _db.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection).Count().Should().Be(0);
    }

    [Fact]
    public async Task TheNewestDay_IsAskedPerMetric()
    {
        (await _store.LatestDayAsync(HealthMetric.Sleep)).Should().BeNull();

        await _store.ReplaceAsync(HealthMetric.Sleep, Day, Day.AddDays(5), Values((0, 7), (5, 8)));
        await _store.ReplaceAsync(HealthMetric.Steps, Day, Day.AddDays(5), Values((2, 4000)));

        (await _store.LatestDayAsync(HealthMetric.Sleep)).Should().Be(Day.AddDays(5));
        (await _store.LatestDayAsync(HealthMetric.Steps)).Should().Be(Day.AddDays(2));
    }

    [Fact]
    public async Task APeriodAcrossTheNewYear_IsOnePeriod()
    {
        var eve = new DateTime(2026, 12, 31);
        await _store.ReplaceAsync(HealthMetric.Steps, eve, eve.AddDays(1),
            new Dictionary<DateTime, double> { [eve] = 3000, [eve.AddDays(1)] = 12000 });

        var rows = await _store.GetRangeAsync(eve, eve.AddDays(1));

        rows.Select(r => r.Id).Should().Equal(20261231, 20270101);
    }

    [Fact]
    public async Task TheJsonExport_CarriesTheDays_AndTheMarkdownDoesNot()
    {
        // Spec 23, D15: the JSON is everything the database holds; the Markdown is a diary to read.
        await _store.ReplaceAsync(HealthMetric.Steps, Day, Day, Values((0, 12345)));
        var export = new ExportService(_db, new Mock<IFileSystemService>().Object, new Mock<IShareService>().Object);

        (await export.BuildAsync(ExportFormat.Json)).Should().Contain("\"health_days\"").And.Contain("12345");
        (await export.BuildAsync(ExportFormat.Markdown)).Should().NotContain("12345");
    }

    [Fact]
    public void TheCollection_IsInTheSchema_SoAnUpgradeReadsIt()
    {
        DatabaseSchema.Collections.Should().Contain(new DatabaseSchema.Collection("health_days", typeof(HealthDay)));
    }
}
