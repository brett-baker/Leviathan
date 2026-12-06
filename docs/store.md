# Microsoft Store: package, price and free trial

## What is in the repository
- `packaging/AppxManifest.template.xml`: the MSIX manifest (full-trust desktop app, `runFullTrust`).
- `tools/New-StorePackage.ps1`: publishes the app, adds the logos, fills the manifest and packs `artifacts\store\Leviathan_<version>_x64.msix`.
  `-TestSign` signs it with a self-signed certificate so it can be installed on this PC before submitting.
- `Leviathan.ViewModels/Licensing/LicenseService.cs`: the rule (free trial, then payment); unit-tested.
- `Leviathan.App/StoreLicenseSource.cs` and `MainWindow.License.cs`: ask the Store for the licence, show the trial banner, and when the trial
  has ended show a dialog with Buy (the Store's own purchase dialog) or Exit.

A build that is not a Store package (Visual Studio, the GitHub release) is never checked and never locked. If the Store cannot be asked, the
user is not locked out.

## What you do in Partner Center (cannot be done from here)
1. Register a developer account (one-time fee; individual or company) and verify identity, tax and payout details.
2. Create the app and reserve the name. Copy the three **Product identity** values: `Package/Identity/Name`, `Package/Identity/Publisher`,
   `Package/Properties/PublisherDisplayName`.
3. Pricing and availability: set the price, and set **Free trial** to 1-30 days (the trial length is chosen there, not in code).
4. Build the package with those values and upload the `.msix` (the Store signs it):
   `.\tools\New-StorePackage.ps1 -IdentityName <Name> -Publisher '<Publisher>' -PublisherDisplayName '<name>' -Version 0.2.9.0`
   Every submission needs a higher version, and the last part must be 0.
5. Listing: description, screenshots, privacy policy URL, age rating. Justify `runFullTrust` in the notes for certification.
6. Submit and wait for certification.

## Try it before submitting
```powershell
.\tools\New-StorePackage.ps1 -TestSign
```
Follow the printed line to trust the certificate (administrator), then open the `.msix`. A test package has no Store licence, so it shows
the app as unlocked (Unknown); the trial banner and the Buy dialog only appear in a package the Store has licensed.

## Not verified yet
- The trial banner, the Buy dialog and the purchase flow need a package uploaded to Partner Center (a draft submission or flight) to see a
  real trial licence. The rule itself is unit-tested.
- The packaged app's settings and data folders, the worker, shell host and media processes, the elevated helper and network shares have not
  been exercised inside the package.
- The in-app updater is inert in a Store copy (it is not installed by Velopack) but its setting is still shown.
- Licences: the project says GPL-3.0-only, ffprobe is a GPL build, and some code is ported from Files (MIT / MPL-2.0). Selling is allowed
  under the GPL, but the Store's terms add restrictions; get this checked before charging.
