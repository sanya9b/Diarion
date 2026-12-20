using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LiteDB;

namespace Diarion.Models;

/// <summary>
/// What a person measured of their body on one day (spec 24, step D): weight, waist, hips, chest.
/// Every field is optional — the owner's word, 2026-12-20: «це не обов'язкові дані для введення» — and
/// so is the whole module, which is off until switched on in the settings. No goals, no "ideal" and
/// no verdicts live here: only what was typed.
/// </summary>
public class BodyMeasurement
{
    /// <summary>
    /// The day as the number yyyyMMdd, and the key: one measurement a day, a second one that day
    /// replaces the first. A number and not a date for the reason <see cref="HealthDay"/> gives: a
    /// date is kept as a moment, and a moment read back in another time zone can be another day.
    /// </summary>
    public int Id { get; set; }

    public double? WeightKg { get; set; }

    public double? WaistCm { get; set; }

    public double? HipsCm { get; set; }

    public double? ChestCm { get; set; }

    [BsonIgnore]
    public DateTime Date => DayOf(Id);

    /// <summary>A row that says nothing is not kept.</summary>
    [BsonIgnore]
    public bool IsEmpty => WeightKg is null && WaistCm is null && HipsCm is null && ChestCm is null;

    public static int KeyOf(DateTime day) => day.Year * 10000 + day.Month * 100 + day.Day;

    public static DateTime DayOf(int key) => new(key / 10000, key / 100 % 100, key % 100);
}

/// <summary>The four things measured, in the order the screen shows them.</summary>
public enum BodyMetric
{
    Weight = 0,
    Waist = 1,
    Hips = 2,
    Chest = 3,
}

/// <summary>What is a measurement and what is not (spec 24, step D). Pure.</summary>
public static class BodyMeasurementRules
{
    public static IReadOnlyList<BodyMetric> Metrics { get; } =
        new[] { BodyMetric.Weight, BodyMetric.Waist, BodyMetric.Hips, BodyMetric.Chest };

    /// <summary>Kilograms a person can weigh, widely: outside it the number is a slip of the finger.</summary>
    public const double MinWeightKg = 20, MaxWeightKg = 400;

    /// <summary>Centimetres around a waist, hips or a chest, as widely.</summary>
    public const double MinGirthCm = 20, MaxGirthCm = 300;

    public static double? ValueOf(BodyMeasurement measurement, BodyMetric metric) => metric switch
    {
        BodyMetric.Weight => measurement.WeightKg,
        BodyMetric.Waist => measurement.WaistCm,
        BodyMetric.Hips => measurement.HipsCm,
        _ => measurement.ChestCm,
    };

    public static void Set(BodyMeasurement measurement, BodyMetric metric, double? value)
    {
        switch (metric)
        {
            case BodyMetric.Weight: measurement.WeightKg = value; break;
            case BodyMetric.Waist: measurement.WaistCm = value; break;
            case BodyMetric.Hips: measurement.HipsCm = value; break;
            default: measurement.ChestCm = value; break;
        }
    }

    /// <summary>
    /// Reads a typed field. An empty field is a valid "not measured" (null, true): nothing here has to
    /// be filled in. A number is kept with one decimal; a comma and a point both separate decimals.
    /// False only for something that is not a number or is outside what a body can measure.
    /// </summary>
    public static bool TryRead(string? text, BodyMetric metric, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!HabitCounting.TryParse(text, out var typed)) return false;

        // Through decimal, and half away from zero: 61,45 is 61,5 to the person who typed it, and as a
        // double it sits a hair under the half.
        var rounded = (double)Math.Round((decimal)typed, 1, MidpointRounding.AwayFromZero);
        var (min, max) = metric == BodyMetric.Weight ? (MinWeightKg, MaxWeightKg) : (MinGirthCm, MaxGirthCm);
        if (rounded < min || rounded > max) return false;

        value = rounded;
        return true;
    }

    /// <summary>"61,4": one decimal at most, as the current language writes numbers.</summary>
    public static string Format(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>The weight of the latest day that has one; null when no day does.</summary>
    public static double? LatestWeight(IEnumerable<BodyMeasurement> measurements)
        => measurements.Where(m => m.WeightKg is not null).OrderByDescending(m => m.Id).FirstOrDefault()?.WeightKg;
}
