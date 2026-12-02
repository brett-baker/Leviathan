using Leviathan.Core.Paths;
using Leviathan.Search;
using Leviathan.ViewModels.Commands;
using Leviathan.ViewModels.Searches;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Leviathan.App;

/// <summary>
/// The search box in the navigation row (spec §13, Ctrl+F): Enter searches the folder shown and everything below it, and the results open as a
/// folder in the same tab (so Back returns). Anything wrong with the text is said in the status bar and nothing runs. While the results list, the
/// status bar counts what was found and searched.
/// </summary>
public sealed partial class MainWindow
{
    /// <inheritdoc />
    public void FocusSearchBox() => OnUi(() =>
    {
        SearchBox.Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
        if (FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox box)
        {
            box.SelectAll();
        }
    });

    // Asked from a pool thread by a session that meets a server it has not seen (spec 7.1): shown here, on the window's own thread.
    private Task<bool> AskToTrustAsync(Leviathan.Providers.Remote.TrustRequest request)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnUi(async () =>
        {
            try
            {
                var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
                {
                    Title = $"Trust {request.Endpoint.Host}?",
                    Content = $"This is the first time Leviathan connects to {request.Endpoint.Host}. Its {request.Kind} is:\n\n{request.Fingerprint}\n\nOnly trust it if you expect this server. Leviathan will remember it and warn you if it ever changes.",
                    PrimaryButtonText = "Trust",
                    CloseButtonText = "Cancel",
                    DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close,
                    XamlRoot = Content.XamlRoot,
                };
                answer.TrySetResult(await dialog.ShowAsync() == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // Another dialog is open or the window is closing: the server is not trusted this time.
                answer.TrySetResult(false);
            }
        });
        return answer.Task;
    }

    // The server refused the sign-in (spec 7.1): ask for the password again, keep it in Credential Manager, and try the folder once more.
    private async Task AskForRemotePasswordAsync(LocationPath location)
    {
        var endpoint = Leviathan.Providers.Remote.RemoteLocationProvider.EndpointOf(location);
        var box = new Microsoft.UI.Xaml.Controls.PasswordBox { Header = $"Password for {endpoint.User ?? "anonymous"}@{endpoint.Host}" };
        var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            Title = "Sign in",
            Content = box,
            PrimaryButtonText = "Sign in",
            CloseButtonText = "Cancel",
            DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        if (await dialog.ShowAsync() == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary)
        {
            App.Host.RemoteSecrets.Set(endpoint, box.Password);
            Run(Leviathan.ViewModels.Commands.CommandIds.NavReload);
        }
    }

    private static void RemoveRemoteConnection(LocationPath where)
    {
        if (App.Host.RemoteConnections.Remove(where) is { } removed)
        {
            App.Host.RemoteSecrets.Set(removed.Endpoint, null);
            App.Actions.Record("network.remove", removed.Location.Value);
        }
    }

    /// <inheritdoc />
    public bool ToggleSearchIndex(LocationPath folder) => App.Host.ToggleSearchIndex(folder);

    /// <summary>Shows the space map of <paramref name="folder"/> (spec §14): the file list goes there and the status hub opens on its Space tab, which draws the map.</summary>
    public void OpenSpaceMap(LocationPath folder) => OnUi(() =>
    {
        if (_bound is { } tab && !string.Equals(tab.History.Current.ToString(), folder.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            Run(Leviathan.ViewModels.Commands.CommandIds.NavGo, folder.Value);
        }

        if (!(_viewModel.Hub.IsOpen && _viewModel.Hub.Tab == Leviathan.ViewModels.Hub.HubTab.Space))
        {
            Run(Leviathan.ViewModels.Commands.CommandIds.HubToggle, parameter: Leviathan.ViewModels.Hub.HubTab.Space);
        }
    });

    // Typing filters the folder shown; the filter waits for a pause in the typing (spec §3.2). Search results are a list of their own: typing there
    // changes nothing until Enter runs a new search.
    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_syncingFilter || args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || ShowsSearchResults())
        {
            return;
        }

        _filterTimer ??= CreateFilterTimer();
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    // Enter, or a click on the magnifier: search this folder and everything below it. The text typed so far was only a filter, so it is cleared first.
    private void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        _filterTimer?.Stop();
        if (string.IsNullOrWhiteSpace(args.QueryText))
        {
            FocusFiles();
            return;
        }

        Run(CommandIds.SearchRun, args.QueryText);
        FocusFiles();
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            _filterTimer?.Stop();
            if (ShowsSearchResults())
            {
                SyncSearchBox();
            }
            else
            {
                SearchBox.Text = string.Empty;
                Run(CommandIds.FilterSet, string.Empty);
            }

            FocusFiles();
        }
        else if (e.Key == VirtualKey.Down && !ShowsSearchResults())
        {
            e.Handled = true;
            FocusFiles();
        }
    }

    private bool ShowsSearchResults() => _bound is { } tab && SearchLocations.TryRead(tab.History.Current) is not null;

    /// <summary>
    /// Shows what the bound tab holds in the one box: the query while it lists search results, else its filter (a tab keeps its own; navigating clears it).
    /// </summary>
    private void SyncSearchBox()
    {
        var text = _bound is { } tab && SearchLocations.TryRead(tab.History.Current) is { } request ? request.QueryText : _bound?.FilterText ?? string.Empty;
        if (SearchBox.Text == text)
        {
            return;
        }

        _syncingFilter = true;
        try
        {
            SearchBox.Text = text;
        }
        finally
        {
            _syncingFilter = false;
        }
    }

    private void SyncFilterBox() => SyncSearchBox();

    // Raised on a pool thread after every batch of results.
    private void OnSearchReported(SearchReport report) => OnUi(() =>
    {
        if (_closed || _bound is not { } tab || SearchLocations.TryRead(tab.History.Current) is not { } shown || shown.QueryText != report.Request.QueryText)
        {
            return;
        }

        MessageText.Text = SearchStatusText.For(report);
    });
}
