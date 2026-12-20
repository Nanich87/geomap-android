namespace GeoMap.Presentation.Services
{
    using System.Threading.Tasks;

    /// <summary>Messages, questions and choices shown over the current page.</summary>
    public interface IDialogService
    {
        /// <summary>Shows a message with one button.</summary>
        /// <param name="title">The title.</param>
        /// <param name="message">The message.</param>
        /// <param name="cancel">The button's text.</param>
        /// <returns>A task that completes when the message is closed.</returns>
        public Task DisplayAlertAsync(string title, string message, string cancel);

        /// <summary>Asks a yes or no question.</summary>
        /// <param name="title">The title.</param>
        /// <param name="message">The question.</param>
        /// <param name="accept">The text of the yes button.</param>
        /// <param name="cancel">The text of the no button.</param>
        /// <returns>True when the user chose <paramref name="accept"/>.</returns>
        public Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel);

        /// <summary>Offers a list of choices.</summary>
        /// <param name="title">The title.</param>
        /// <param name="cancel">The text of the cancel button, if any.</param>
        /// <param name="destruction">The text of a destructive choice shown apart, if any.</param>
        /// <param name="buttons">The choices.</param>
        /// <returns>The text of the chosen button, or null when the list was closed.</returns>
        public Task<string?> DisplayActionSheetAsync(string title, string? cancel, string? destruction, params string[] buttons);

        /// <summary>Asks for a line of text.</summary>
        /// <param name="title">The title.</param>
        /// <param name="message">The question.</param>
        /// <param name="accept">The text of the OK button.</param>
        /// <param name="cancel">The text of the cancel button.</param>
        /// <param name="placeholder">A hint shown in the empty field, if any.</param>
        /// <param name="maxLength">The most characters; -1 for no limit.</param>
        /// <param name="keyboard">The keyboard to show.</param>
        /// <param name="initialValue">The text the field starts with.</param>
        /// <returns>The text, or null when the user cancelled.</returns>
        public Task<string?> DisplayPromptAsync(
            string title,
            string message,
            string accept = "OK",
            string cancel = "Cancel",
            string? placeholder = null,
            int maxLength = -1,
            PromptKeyboard keyboard = PromptKeyboard.Default,
            string initialValue = "");
    }
}
