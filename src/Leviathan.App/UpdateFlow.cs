using Leviathan.ViewModels.Updates;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Leviathan.App;

/// <summary>
/// What the buttons "Restart and update" and "Update when I close" do, shared by Settings and the status hub (release plan §4): nothing
/// is installed unless the user presses one; running jobs are named and can be waited for; a failure leaves the running copy as it was.
/// </summary>
internal static class UpdateFlow
{
    private static Action? _cancelWaiting;

    /// <summary>Whether a "restart when the jobs are done" wait is running, which the button then cancels.</summary>
    public static bool IsWaitingForJobs => App.Host.UpdateInstaller.State == InstallState.WaitingForJobs;

    /// <summary>Cancels the wait for jobs (the user stays on this version for now).</summary>
    public static void CancelWaiting() => _cancelWaiting?.Invoke();

    /// <summary>Downloads the update, asks about running jobs, restarts into the new version.</summary>
    public static async Task RestartAndUpdateAsync(XamlRoot root)
    {
        var installer = App.Host.UpdateInstaller;
        if (installer.State == InstallState.WaitingForJobs)
        {
            CancelWaiting();
            return;
        }

        var jobs = installer.Jobs;
        var waitForJobs = false;
        if (jobs.Total > 0)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = "Jobs are running",
                Content = $"{jobs.Describe()}. If you restart now they are saved and carry on after the restart. Or wait for them to finish and restart after that.",
                PrimaryButtonText = "Wait for them",
                SecondaryButtonText = "Restart now",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.None)
            {
                return;
            }

            waitForJobs = choice == ContentDialogResult.Primary;
        }

        using var installing = new CancellationTokenSource();
        _cancelWaiting = installing.Cancel;
        try
        {
            await installer.ApplyAsync(waitForJobs, installing.Token);
            if (installer.State == InstallState.Applying)
            {
                // The installer was started and waits for this process to end.
                Application.Current.Exit();
            }
        }
        catch (OperationCanceledException)
        {
            // The user chose to stay on this version.
        }
        finally
        {
            _cancelWaiting = null;
        }
    }

    /// <summary>Downloads the update now and has it installed when Leviathan is closed; the work in progress is not touched.</summary>
    public static Task UpdateWhenClosedAsync() => App.Host.UpdateInstaller.InstallOnExitAsync(CancellationToken.None);
}
