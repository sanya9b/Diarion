using Microsoft.Maui.Controls;

namespace Diarion.Controls;

public partial class SleepSection : ContentView
{
    /// <summary>
    /// What Apple Health measured for the night, as a ready line ("Apple Health: 07 h 25 m"); empty
    /// when there is nothing to show. Set by the page: the entry this block binds to knows nothing
    /// about Health, and should not.
    /// </summary>
    public static readonly BindableProperty MeasuredSleepProperty = BindableProperty.Create(
        nameof(MeasuredSleep), typeof(string), typeof(SleepSection), string.Empty,
        propertyChanged: (bindable, _, value) => ((SleepSection)bindable).ShowMeasuredSleep(value as string));

    public string MeasuredSleep
    {
        get => (string)GetValue(MeasuredSleepProperty);
        set => SetValue(MeasuredSleepProperty, value);
    }

    public SleepSection()
    {
        InitializeComponent();
    }

    private void ShowMeasuredSleep(string? line)
    {
        MeasuredSleepLabel.Text = line ?? string.Empty;
        MeasuredSleepLabel.IsVisible = !string.IsNullOrEmpty(line);
    }
}
