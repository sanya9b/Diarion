using System.Threading.Tasks;

namespace Diarion.Services;

public interface IDialogService
{
    Task ShowAlertAsync(string title, string message, string cancel = "OK");
    Task<bool> ShowConfirmationAsync(string title, string message, string accept = "Yes", string cancel = "No");
    Task<string> ShowPromptAsync(string title, string message, string accept = "OK", string cancel = "Cancel");

    /// <summary>
    /// Asks for a number: the numeric keyboard, and <paramref name="initialValue"/> already in the
    /// field so that a correction is a correction and not a retyping; the field takes no more than
    /// <paramref name="maxLength"/> characters. Returns what was typed, as text (the caller knows
    /// what a number is for it), or null when the user backed out — an empty field accepted is not that.
    /// </summary>
    Task<string?> ShowNumberPromptAsync(
        string title, string message, string accept, string cancel, string initialValue, int maxLength);

    /// <summary>
    /// Asks the user to pick one of several actions. Returns the chosen label, or null if they backed out
    /// — which a two-button confirmation cannot express, and a destructive choice needs to be able to.
    /// </summary>
    Task<string?> ShowActionSheetAsync(string title, string cancel, params string[] options);
}
