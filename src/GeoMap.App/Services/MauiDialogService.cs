namespace GeoMap.App.Services
{
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>Dialogs over the shell's current page.</summary>
    public sealed class MauiDialogService : IDialogService
    {
        /// <inheritdoc />
        public Task DisplayAlertAsync(string title, string message, string cancel)
        {
            return Shell.Current.DisplayAlertAsync(title, message, cancel);
        }

        /// <inheritdoc />
        public Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel)
        {
            return Shell.Current.DisplayAlertAsync(title, message, accept, cancel);
        }

        /// <inheritdoc />
        public Task<string?> DisplayActionSheetAsync(string title, string? cancel, string? destruction, params string[] buttons)
        {
            return Shell.Current.DisplayActionSheetAsync(title, cancel, destruction, buttons)!;
        }

        /// <inheritdoc />
        public Task<string?> DisplayPromptAsync(
            string title,
            string message,
            string accept = "OK",
            string cancel = "Cancel",
            string? placeholder = null,
            int maxLength = -1,
            PromptKeyboard keyboard = PromptKeyboard.Default,
            string initialValue = "")
        {
            var mauiKeyboard = keyboard switch
            {
                PromptKeyboard.Url => Keyboard.Url,
                PromptKeyboard.Numeric => Keyboard.Numeric,
                _ => Keyboard.Default,
            };
            return Shell.Current.DisplayPromptAsync(title, message, accept, cancel, placeholder, maxLength, mauiKeyboard, initialValue)!;
        }
    }
}
