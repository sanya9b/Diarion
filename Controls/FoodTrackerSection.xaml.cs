using Diarion.ViewModels;

namespace Diarion.Controls;

public partial class FoodTrackerSection : ContentView
{
    /// <summary>
    /// The photos of the day's meals (spec 24, step F). They are records of their own, not fields
    /// of the entry this block is bound to, so the page hands them in beside it.
    /// </summary>
    public static readonly BindableProperty MealPhotosProperty = BindableProperty.Create(
        nameof(MealPhotos), typeof(MealPhotosViewModel), typeof(FoodTrackerSection));

    public FoodTrackerSection()
    {
        InitializeComponent();
    }

    public MealPhotosViewModel? MealPhotos
    {
        get => (MealPhotosViewModel?)GetValue(MealPhotosProperty);
        set => SetValue(MealPhotosProperty, value);
    }
}