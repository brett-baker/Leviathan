using Leviathan.ViewModels.Licensing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Leviathan.App;

/// <summary>
/// The free-trial-then-pay rule of the Store build. Does nothing in any other build. While the trial runs a banner counts the days down;
/// when it has ended the app asks for payment before it is used. The check never touches the UI thread's work: it is one async call, and
/// when the Store cannot be asked the user is not locked out (<see cref="LicenseKind.Unknown"/>).
/// </summary>
public sealed partial class MainWindow
{
    private StoreLicenseSource? _store;
    private LicenseService? _license;
    private bool _licenseStarted;

    // Called once the window is on screen: the dialogs need a XamlRoot, and the Store needs a window handle.
    private void StartLicenseCheck() => Root.Loaded += async (_, _) =>
    {
        if (_licenseStarted)
        {
            return;
        }

        _licenseStarted = true;
        _store = new StoreLicenseSource(() => WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (!_store.IsPackaged)
        {
            return;
        }

        _license = new LicenseService(_store, TimeProvider.System);
        await CheckLicenseAsync();

        // A trial can end while the app is open: ask again every hour.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromHours(1);
        timer.Tick += async (_, _) => await CheckLicenseAsync();
        timer.Start();
    };

    private bool _askingToBuy;

    private async Task CheckLicenseAsync()
    {
        if (_closed || _license is null || _askingToBuy)
        {
            return;
        }

        var state = await _license.CheckAsync(CancellationToken.None);
        if (_closed)
        {
            return;
        }

        TrialBar.IsOpen = state.IsTrial;
        if (state.IsTrial)
        {
            TrialBar.Title = state.DaysLeft == 1 ? "Free trial: the last day" : $"Free trial: {state.DaysLeft} days left";
            TrialBar.Message = "Buy Leviathan to keep using it after the trial.";
        }

        if (state.RequiresPurchase)
        {
            await AskToBuyAsync();
        }
    }

    // The trial has ended: Buy opens the Store's own purchase dialog; Exit closes the app. Nothing else is offered, so the dialog comes back
    // until the app is bought.
    private async Task AskToBuyAsync()
    {
        _askingToBuy = true;
        try
        {
            while (!_closed && _store is not null)
            {
                var dialog = new ContentDialog
                {
                    Title = "Your free trial has ended",
                    Content = "Buy Leviathan to keep using it. Your settings and files are untouched.",
                    PrimaryButtonText = "Buy",
                    CloseButtonText = "Exit",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    Close();
                    return;
                }

                if (await BuyAsync())
                {
                    return;
                }
            }
        }
        finally
        {
            _askingToBuy = false;
        }
    }

    private async Task<bool> BuyAsync()
    {
        try
        {
            var bought = _store is not null && await _store.PurchaseAsync(CancellationToken.None);
            if (bought)
            {
                TrialBar.IsOpen = false;
            }

            return bought;
        }
        catch (IOException ex)
        {
            MessageText.Text = ex.Message;
            return false;
        }
    }

    private async void OnTrialBuyClick(object sender, RoutedEventArgs e) => await BuyAsync();
}
