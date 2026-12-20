using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

public class HabitsSectionViewModelTests
{
    private readonly Mock<IHabitService> _habitServiceMock;
    private readonly Mock<IDialogService> _dialogServiceMock;
    private readonly Mock<ICalendarService> _calendarServiceMock;
    private readonly Mock<ICycleLogService> _cycleLogServiceMock;
    private readonly Mock<IProfileService> _profileServiceMock;
    private readonly Mock<ITodoService> _todoServiceMock;
    private readonly Mock<INavigationService> _navigationServiceMock;

    private readonly CalendarSectionViewModel _calendarSection;
    private readonly HabitsSectionViewModel _viewModel;

    public HabitsSectionViewModelTests()
    {
        _habitServiceMock = new Mock<IHabitService>();
        _dialogServiceMock = new Mock<IDialogService>();
        _calendarServiceMock = new Mock<ICalendarService>();
        _cycleLogServiceMock = new Mock<ICycleLogService>();
        _profileServiceMock = new Mock<IProfileService>();
        _todoServiceMock = new Mock<ITodoService>();
        _navigationServiceMock = new Mock<INavigationService>();

        _calendarSection = new CalendarSectionViewModel(
            _calendarServiceMock.Object,
            _cycleLogServiceMock.Object,
            _profileServiceMock.Object,
            _todoServiceMock.Object,
            new Mock<IDispatcherService>().Object);

        _viewModel = new HabitsSectionViewModel(
            _habitServiceMock.Object,
            _dialogServiceMock.Object,
            _calendarSection,
            _navigationServiceMock.Object);
    }

    [Fact]
    public void ToggleEditHabitsMode_TogglesValue()
    {
        // Act
        _viewModel.ToggleEditHabitsModeCommand.Execute(null);

        // Assert
        _viewModel.IsEditHabitsMode.Should().BeTrue();

        // Act
        _viewModel.ToggleEditHabitsModeCommand.Execute(null);

        // Assert
        _viewModel.IsEditHabitsMode.Should().BeFalse();
    }

    [Fact]
    public async Task AddHabitAsync_NavigatesToEditor()
    {
        await _viewModel.AddHabitCommand.ExecuteAsync(null);

        _navigationServiceMock.Verify(
            s => s.NavigateToAsync("HabitEditor", It.IsAny<System.Collections.Generic.IDictionary<string, object>>()),
            Times.Once);
    }

    [Fact]
    public async Task EditHabitAsync_NavigatesToEditorWithHabitId()
    {
        var habitId = Guid.NewGuid();
        var item = new HabitItemViewModel(new HabitItem { HabitId = habitId, Name = "Water" });

        await _viewModel.EditHabitCommand.ExecuteAsync(item);

        _navigationServiceMock.Verify(
            s => s.NavigateToAsync("HabitEditor", It.Is<System.Collections.Generic.IDictionary<string, object>>(
                d => d.ContainsKey("HabitId") && (string)d["HabitId"] == habitId.ToString())),
            Times.Once);
    }

    // --- The amount of a counted habit typed by hand (spec 24, step C) ---

    private static HabitItemViewModel CountedRow(double? amount = null) => new(new HabitItem
    {
        HabitId = Guid.NewGuid(),
        Name = "Water",
        Amount = amount,
        Measure = new HabitMeasure { Unit = "ml", DailyGoal = 2000, Step = 250 },
    });

    private void TheUserTypes(string? typed) =>
        _dialogServiceMock
            .Setup(d => d.ShowNumberPromptAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(typed);

    [Fact]
    public async Task EnterHabitAmount_AsksWithThePresentAmountInTheField_AndPutsWhatWasTyped()
    {
        var row = CountedRow(amount: 750);
        TheUserTypes("1250");

        await _viewModel.EnterHabitAmountCommand.ExecuteAsync(row);

        _dialogServiceMock.Verify(d => d.ShowNumberPromptAsync(
            "Water", It.Is<string>(message => message.Contains("2000 ml")), It.IsAny<string>(), It.IsAny<string>(), "750", It.IsAny<int>()), Times.Once);
        row.Amount.Should().Be(1250);
        row.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task EnterHabitAmount_ReachingTheGoal_TicksTheDay()
    {
        var row = CountedRow();
        TheUserTypes("2000");

        await _viewModel.EnterHabitAmountCommand.ExecuteAsync(row);

        row.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task EnterHabitAmount_BackedOut_ChangesNothing()
    {
        var row = CountedRow(amount: 750);
        TheUserTypes(null);

        await _viewModel.EnterHabitAmountCommand.ExecuteAsync(row);

        row.Amount.Should().Be(750);
    }

    [Fact]
    public async Task EnterHabitAmount_AnEmptyFieldAccepted_IsNothingCounted()
    {
        var row = CountedRow(amount: 750);
        TheUserTypes("");

        await _viewModel.EnterHabitAmountCommand.ExecuteAsync(row);

        row.Amount.Should().BeNull();
    }

    [Fact]
    public async Task EnterHabitAmount_NotANumber_SaysSo_AndChangesNothing()
    {
        var row = CountedRow(amount: 750);
        TheUserTypes("a lot");

        await _viewModel.EnterHabitAmountCommand.ExecuteAsync(row);

        row.Amount.Should().Be(750);
        _dialogServiceMock.Verify(d => d.ShowAlertAsync("Water", It.IsAny<string>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task EnterHabitAmount_OnAYesNoHabit_AsksNothing()
    {
        var row = new HabitItemViewModel(new HabitItem { HabitId = Guid.NewGuid(), Name = "Reading" });

        await _viewModel.EnterHabitAmountCommand.ExecuteAsync(row);

        _dialogServiceMock.Verify(d => d.ShowNumberPromptAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }
}
