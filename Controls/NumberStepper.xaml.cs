using System;
using Diarion.Resources.Localization;
using Microsoft.Maui.Controls;

namespace Diarion.Controls;

/// <summary>
/// A whole number between <see cref="Minimum"/> and <see cref="Maximum"/>, changed one at a time;
/// see the XAML. <see cref="Value"/> binds two-way by default. A value that arrives from outside the
/// range (an old profile) is shown as it is, and the first press brings it inside.
/// </summary>
public partial class NumberStepper : ContentView
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(int), typeof(NumberStepper), 0, BindingMode.TwoWay,
            propertyChanged: OnRangeOrValueChanged);

    public static readonly BindableProperty MinimumProperty =
        BindableProperty.Create(nameof(Minimum), typeof(int), typeof(NumberStepper), 0,
            propertyChanged: OnRangeOrValueChanged);

    public static readonly BindableProperty MaximumProperty =
        BindableProperty.Create(nameof(Maximum), typeof(int), typeof(NumberStepper), 100,
            propertyChanged: OnRangeOrValueChanged);

    /// <summary>What is being counted, for a screen reader: "Тривалість циклу". The buttons add "менше" and "більше".</summary>
    public static readonly BindableProperty SubjectProperty =
        BindableProperty.Create(nameof(Subject), typeof(string), typeof(NumberStepper), string.Empty,
            propertyChanged: (bindable, _, _) => ((NumberStepper)bindable).Describe());

    public NumberStepper()
    {
        InitializeComponent();
        Describe();
        ShowReach();
    }

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int Minimum
    {
        get => (int)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public int Maximum
    {
        get => (int)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public string Subject
    {
        get => (string)GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    private static void OnRangeOrValueChanged(BindableObject bindable, object oldValue, object newValue)
        => ((NumberStepper)bindable).ShowReach();

    private void OnMinusClicked(object? sender, EventArgs e) => Value = Math.Clamp(Value - 1, Minimum, Math.Max(Minimum, Maximum));

    private void OnPlusClicked(object? sender, EventArgs e) => Value = Math.Clamp(Value + 1, Minimum, Math.Max(Minimum, Maximum));

    /// <summary>A button that can go no further is switched off rather than left to do nothing.</summary>
    private void ShowReach()
    {
        MinusButton.IsEnabled = Value > Minimum;
        PlusButton.IsEnabled = Value < Maximum;
    }

    private void Describe()
    {
        SemanticProperties.SetDescription(MinusButton, string.Format(AppResources.StepperDecreaseFormat, Subject).Trim());
        SemanticProperties.SetDescription(PlusButton, string.Format(AppResources.StepperIncreaseFormat, Subject).Trim());
    }
}
