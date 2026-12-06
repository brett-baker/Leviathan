using System.Runtime.InteropServices;
using Leviathan.ViewModels.Licensing;
using Windows.Services.Store;

namespace Leviathan.App;

/// <summary>
/// The Microsoft Store behind <see cref="ILicenseSource"/>: the licence (trial or purchase) and the purchase prompt. Only a copy installed
/// from an MSIX package (the Store build) has package identity; every other copy answers "not packaged" and is never asked (release plan:
/// Store). A desktop app must give the Store object a window to anchor its dialogs to, so the handle comes from the main window.
/// </summary>
internal sealed partial class StoreLicenseSource(Func<nint> windowHandle) : ILicenseSource
{
    private const int AppModelErrorNoPackage = 15700;

    /// <inheritdoc />
    public bool IsPackaged { get; } = DetectPackage();

    /// <inheritdoc />
    public async Task<LicenseSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        try
        {
            var license = await Context().GetAppLicenseAsync().AsTask(cancellationToken).ConfigureAwait(false);
            return new LicenseSnapshot(license.IsActive, license.IsTrial, license.IsTrial ? license.ExpirationDate : null);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            throw new IOException($"The Store could not be asked: {ex.Message}", ex);
        }
    }

    /// <summary>Opens the Store's own purchase dialog for this app; true when the user bought it.</summary>
    public async Task<bool> PurchaseAsync(CancellationToken cancellationToken)
    {
        try
        {
            var context = Context();
            var product = await context.GetStoreProductForCurrentAppAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (product.Product is not { } app)
            {
                return false;
            }

            var result = await app.RequestPurchaseAsync().AsTask(cancellationToken).ConfigureAwait(false);
            return result.Status is StorePurchaseStatus.Succeeded or StorePurchaseStatus.AlreadyPurchased;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            throw new IOException($"The Store could not complete the purchase: {ex.Message}", ex);
        }
    }

    private StoreContext Context()
    {
        var context = StoreContext.GetDefault();
        WinRT.Interop.InitializeWithWindow.Initialize(context, windowHandle());
        return context;
    }

    private static bool DetectPackage()
    {
        var length = 0u;
        return GetCurrentPackageFullName(ref length, 0) != AppModelErrorNoPackage;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint packageFullNameLength, nint packageFullName);
}
