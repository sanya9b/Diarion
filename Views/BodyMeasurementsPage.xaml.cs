using Diarion.ViewModels;

namespace Diarion.Views;

public partial class BodyMeasurementsPage : ContentPage
{
    private readonly BodyMeasurementsViewModel _viewModel;

    public BodyMeasurementsPage(BodyMeasurementsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }

    /// <summary>
    /// A day of the history goes into the form, and the form is at the top of the page: the page goes
    /// there too, or the tap would look like it did nothing.
    /// </summary>
    private async void OnHistoryRowTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not BindableObject { BindingContext: BodyMeasurementRow row }) return;

        _viewModel.ShowRowCommand.Execute(row);
        await PageScroll.ScrollToAsync(0, 0, animated: false);
    }
}
