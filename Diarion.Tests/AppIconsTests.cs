using System.Linq;
using System.Reflection;
using Diarion.Models;
using Diarion.Resources.Icons;
using FluentAssertions;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The drawn icons that replaced colour emoji. A typo in a path string does not fail the build: XAML
/// takes the geometry through x:Static, so a broken one would only show up as an empty space on screen.
/// </summary>
public class AppIconsTests
{
    public static TheoryData<string> IconNames()
    {
        var data = new TheoryData<string>();
        foreach (var p in typeof(AppIcons).GetProperties(BindingFlags.Public | BindingFlags.Static)
                     .Where(p => p.PropertyType == typeof(Geometry)))
            data.Add(p.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(IconNames))]
    public void EveryIcon_ParsesIntoAtLeastOneFigure(string name)
    {
        var geometry = (Geometry)typeof(AppIcons).GetProperty(name)!.GetValue(null)!;

        geometry.Should().BeOfType<PathGeometry>()
            .Which.Figures.Should().NotBeEmpty($"{name} must draw something");
    }

    [Fact]
    public void NoArcOfTheDumbbell_SpansMoreThanItsDiameter()
    {
        // MAUI does not widen an arc whose ends lie further apart than its diameter: it draws one that
        // misses both ends. The dumbbell is a turned drawing with rounded coordinates, which put a half
        // circle exactly there; its round ends are two quarter arcs each for that reason.
        var geometry = (PathGeometry)AppIcons.Dumbbell;

        foreach (var figure in geometry.Figures)
        {
            var from = figure.StartPoint;
            foreach (var segment in figure.Segments)
            {
                if (segment is ArcSegment arc)
                {
                    var diameter = 2 * System.Math.Min(arc.Size.Width, arc.Size.Height);
                    from.Distance(arc.Point).Should().BeLessThanOrEqualTo(diameter + 1e-9,
                        $"the arc ending at {arc.Point} must fit its own circle");
                }

                from = EndOf(segment, from);
            }
        }
    }

    [Fact]
    public void TheDumbbell_IsTwoPlatesASideAHandleAndALineBetweenThePlates()
    {
        // Two closed outlines, the pair of plates at each end, and three open strokes: the handle and
        // the line the owner asked for between the plates of each side (2026-12-12).
        var figures = ((PathGeometry)AppIcons.Dumbbell).Figures;

        figures.Count(f => f.IsClosed).Should().Be(2);
        figures.Count(f => !f.IsClosed).Should().Be(3);
    }

    private static Point EndOf(PathSegment segment, Point from) => segment switch
    {
        LineSegment line => line.Point,
        ArcSegment arc => arc.Point,
        BezierSegment curve => curve.Point3,
        QuadraticBezierSegment curve => curve.Point2,
        PolyLineSegment lines when lines.Points.Count > 0 => lines.Points[^1],
        PolyBezierSegment curves when curves.Points.Count > 0 => curves.Points[^1],
        PolyQuadraticBezierSegment curves when curves.Points.Count > 0 => curves.Points[^1],
        _ => from
    };

    [Fact]
    public void EachRead_HandsOutAFreshGeometry()
    {
        // One Geometry shared by two Paths is the kind of cross-element sharing MAUI handles badly.
        AppIcons.Calendar.Should().NotBeSameAs(AppIcons.Calendar);
    }

    [Fact]
    public void EveryStatisticsTab_CarriesADrawnIcon()
    {
        var vm = StatisticsRangeTests.BuildViewModel(out _);

        vm.Tabs.Should().NotBeEmpty();
        vm.Tabs.Should().OnlyContain(t => t.IconGeometry is PathGeometry);
    }

    [Theory]
    [InlineData(Season.Winter, AppIcons.SnowflakePath)]
    [InlineData(Season.Spring, AppIcons.SproutPath)]
    [InlineData(Season.Summer, AppIcons.SunPath)]
    [InlineData(Season.Autumn, AppIcons.LeafPath)]
    public void EverySeason_HasItsOwnSign(Season season, string path)
    {
        var expected = (PathGeometry)AppIcons.Parse(path);
        var actual = AppIcons.ForSeason(season).Should().BeOfType<PathGeometry>().Subject;
        actual.Figures.Count.Should().Be(expected.Figures.Count);
        actual.Figures[0].StartPoint.Should().Be(expected.Figures[0].StartPoint);
    }
}
