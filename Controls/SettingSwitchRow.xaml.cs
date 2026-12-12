using Microsoft.Maui.Controls;

namespace Diarion.Controls;

/// <summary>
/// A switch of the settings screen with its name and one line on what it does; see the XAML.
/// <see cref="IsToggled"/> binds two-way by default, like the switch it wraps.
/// </summary>
public partial class SettingSwitchRow : ContentView
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(SettingSwitchRow), string.Empty);

    public static readonly BindableProperty NoteProperty =
        BindableProperty.Create(nameof(Note), typeof(string), typeof(SettingSwitchRow), string.Empty,
            propertyChanged: (bindable, _, _) => ((SettingSwitchRow)bindable).OnPropertyChanged(nameof(HasNote)));

    public static readonly BindableProperty IsToggledProperty =
        BindableProperty.Create(nameof(IsToggled), typeof(bool), typeof(SettingSwitchRow), false, BindingMode.TwoWay);

    public static readonly BindableProperty IsSwitchEnabledProperty =
        BindableProperty.Create(nameof(IsSwitchEnabled), typeof(bool), typeof(SettingSwitchRow), true);

    public SettingSwitchRow()
    {
        InitializeComponent();
    }

    /// <summary>What the switch is called.</summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>One line on what the switch does. Without it the row is the name alone.</summary>
    public string Note
    {
        get => (string)GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    public bool HasNote => !string.IsNullOrEmpty(Note);

    public bool IsToggled
    {
        get => (bool)GetValue(IsToggledProperty);
        set => SetValue(IsToggledProperty, value);
    }

    /// <summary>False while the switch must not be pressed (its last press is still being carried out).</summary>
    public bool IsSwitchEnabled
    {
        get => (bool)GetValue(IsSwitchEnabledProperty);
        set => SetValue(IsSwitchEnabledProperty, value);
    }
}
