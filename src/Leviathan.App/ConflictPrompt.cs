using Leviathan.Contracts;
using Leviathan.ViewModels.Hub;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Leviathan.App;

/// <summary>
/// The conflict dialog of a job (spec §12.4), shared by the "Resolve conflicts…" button on the Operations tab and the dialog that opens by itself
/// when the user chose that way of being asked. One dialog at a time (ContentDialogs cannot stack); Cancel leaves the job waiting, so closing it
/// never overwrites anything.
/// </summary>
internal static class ConflictPrompt
{
    private static bool _open;

    /// <summary>Shows the dialog for <paramref name="entry"/> and sends the answer to its job. Does nothing when a conflict dialog is already open.</summary>
    /// <param name="root">The window the dialog belongs to.</param>
    /// <param name="entry">The job and its question.</param>
    /// <param name="defaultRule">The rule the list starts on (the user's default).</param>
    public static async Task ShowAsync(XamlRoot root, OperationEntry entry, ConflictPolicy defaultRule)
    {
        if (_open || entry.Conflicts is not { } conflicts)
        {
            return;
        }

        _open = true;
        try
        {
            var model = new ConflictDialogModel(conflicts) { ForAll = defaultRule == ConflictPolicy.Ask ? ConflictPolicy.KeepBoth : defaultRule };
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = model.Title,
                Content = new ConflictDialogContent(model),
                PrimaryButtonText = "Continue",
                CloseButtonText = "Decide later",
                DefaultButton = ContentDialogButton.Primary,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 960.0;
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await App.Host.JobActions.AnswerConflictsAsync(entry, model.ToAnswer());
            }
        }
        finally
        {
            _open = false;
        }
    }
}
