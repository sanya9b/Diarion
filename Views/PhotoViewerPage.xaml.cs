using Diarion.ViewModels;

namespace Diarion.Views;

public partial class PhotoViewerPage : ContentPage, IQueryAttributable
{
    private readonly PhotoViewerViewModel _viewModel;

    public PhotoViewerPage(PhotoViewerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    /// <summary>The id of the photo to show comes with the navigation.</summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue(PhotoRoutes.PhotoIdParameter, out var photoId)) return;

        // Shell hands the same parameters over again on every later visit unless they are taken out.
        query.Clear();

        _ = _viewModel.LoadAsync(photoId as string);
    }

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
