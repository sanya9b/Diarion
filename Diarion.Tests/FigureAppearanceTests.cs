using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Diarion.Models;
using Diarion.Models.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>What the exercise figure looks like before a person chooses, and what they may choose (spec 22, D17).</summary>
public class FigureAppearanceTests
{
    [Theory]
    [InlineData(GenderType.Male, ExerciseFigure.Male)]
    [InlineData(GenderType.Female, ExerciseFigure.Female)]
    [InlineData(GenderType.Other, ExerciseFigure.Female)]
    [InlineData(GenderType.NotSpecified, ExerciseFigure.Female)]
    public void DefaultFigure_IsMaleOnlyForAProfileThatSaysMale(GenderType gender, ExerciseFigure expected)
    {
        FigureAppearance.DefaultFigure(gender).Should().Be(expected);
    }

    [Fact]
    public void SkinTones_AreSixFromTheDarkestToTheLightest()
    {
        var tones = FigureAppearance.SkinTones;

        tones.Should().HaveCount(6).And.OnlyHaveUniqueItems();
        tones.Should().OnlyContain(tone => Regex.IsMatch(tone, "^#[0-9A-F]{6}$"));
        tones.Select(Brightness).Should().BeInAscendingOrder();
    }

    [Fact]
    public void DefaultSkinTone_IsOneOfTheTonesOnOffer()
    {
        FigureAppearance.SkinTones.Should().Contain(FigureAppearance.DefaultSkinTone);
    }

    [Fact]
    public void HairAndClothingColors_AreSixEach()
    {
        foreach (var colors in new[] { FigureAppearance.HairColors, FigureAppearance.ClothingColors })
        {
            colors.Should().HaveCount(6).And.OnlyHaveUniqueItems();
            colors.Should().OnlyContain(color => Regex.IsMatch(color, "^#[0-9A-F]{6}$"));
        }
    }

    private static double Brightness(string hex)
    {
        var channel = new Func<int, int>(at => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        return 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5);
    }
}
