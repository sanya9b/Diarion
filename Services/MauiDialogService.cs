using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace Diarion.Services;

public class MauiDialogService : IDialogService
{
    private static Page? GetActivePage()
    {
        if (Shell.Current?.CurrentPage is Page currentPage)
        {
            return currentPage;
        }

        if (Application.Current?.Windows.Count > 0)
        {
            return Application.Current.Windows[0].Page;
        }

        return null;
    }

    public Task ShowAlertAsync(string title, string message, string cancel = "OK")
    {
        var page = GetActivePage();
        return page is null ? Task.CompletedTask : page.DisplayAlertAsync(title, message, cancel);
    }

    public Task<bool> ShowConfirmationAsync(string title, string message, string accept = "Yes", string cancel = "No")
    {
        var page = GetActivePage();
        return page is null ? Task.FromResult(false) : page.DisplayAlertAsync(title, message, accept, cancel);
    }

    public Task<string> ShowPromptAsync(string title, string message, string accept = "OK", string cancel = "Cancel")
    {
        var page = GetActivePage();
        return page is null ? Task.FromResult(string.Empty) : page.DisplayPromptAsync(title, message, accept, cancel);
    }

    public async Task<string?> ShowNumberPromptAsync(
        string title, string message, string accept, string cancel, string initialValue, int maxLength)
    {
        var page = GetActivePage();
        if (page is null) return null;

        // The system prompt gives null for the cancel button and the typed text, empty included, for accept.
        return await page.DisplayPromptAsync(
            title, message, accept, cancel,
            placeholder: null, maxLength: maxLength, keyboard: Keyboard.Numeric, initialValue: initialValue);
    }

    public async Task<string?> ShowActionSheetAsync(string title, string cancel, params string[] options)
    {
        var page = GetActivePage();
        if (page is null) return null;

        var chosen = await page.DisplayActionSheetAsync(title, cancel, null, options);
        // Backing out arrives either as the cancel label or, on some platforms, as nothing at all.
        return chosen == null || chosen == cancel ? null : chosen;
    }
}
