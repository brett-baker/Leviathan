# Leviathan

**A Windows 11 file manager for people whose files live on a NAS.**

Leviathan treats a network share as a first-class place to work, not as a slow disk. It never freezes when a share goes quiet, it never loses a copy when the power or the network drops, and it has a keyboard-driven mode for working through hundreds of videos in an evening.

[Download](https://github.com/brett-baker/Leviathan/releases) · [Getting started](#getting-started) · [What's in the box](#built-in-tools) · [Architecture](#architecture) · [Contributing](#contributing)

> **Status: beta.** Leviathan is feature-complete against its specification and in daily use, but it is young. Expect rough edges, read [Known gaps](#known-gaps-and-honest-limits) before you trust it with the only copy of anything, and please report what you find.

<!-- Screenshots: main window, split view with preview pane, triage mode, space map, compare and sync. -->

## Contents

- [Description](#description)
  - [What it is](#what-it-is)
  - [Why it exists](#why-it-exists)
  - [How it is different](#how-it-is-different)
  - [Where it is at its best](#where-it-is-at-its-best)
  - [Built-in tools](#built-in-tools)
  - [Dependencies](#dependencies)
- [Getting started](#getting-started)
- [Architecture](#architecture)
- [Contributing](#contributing)
- [Known gaps and honest limits](#known-gaps-and-honest-limits)
- [Credits](#credits) · [Licence](#licence) · [Privacy and code signing](#privacy-and-code-signing)

---

## Description

### What it is

Leviathan is a tabbed, dual-pane file manager written in C# on WinUI 3 and .NET 10. It does what you expect of one: tabs and windows, a sidebar tree, an address bar with breadcrumbs, details, list, tile, gallery and Miller-column views, a preview pane, a right-click menu that includes your shell extensions (7-Zip, Git and the rest), drag and drop, cut, copy and paste, undo.

What sets it apart is what it does when things go wrong, and the tools it adds for people with a lot of files: a video triage mode, a space map, folder compare and sync, a duplicate finder, bulk rename and a search that understands sizes, dates, tags and media properties.

### Why it exists

I keep a few terabytes of media on a Synology NAS. Explorer is fine until a share sleeps, a cable is pulled mid-copy, or a folder holds 40,000 files, and then it hangs, shows a blank window, or quietly gives up on a copy. Every file manager I tried had the same weakness, because they were all designed for local disks and later taught about networks.

Leviathan starts from the other end. The rules it is built on:

1. **The window never freezes.** Nothing that touches a disk, a share, the shell or a video runs on the UI thread. Every call is async, cancellable and has a timeout. Lists are virtualised, results arrive in batches, and a watchdog flags any stall over 50 ms as a bug.
2. **Network first.** SMB shares, SFTP, FTP, FTPS and NFS are ordinary locations. A dead share fails fast with a plain explanation, retries with back-off, and affects only the tab that is looking at it, not the tree, the status bar or the other tabs.
3. **Nothing is ever lost.** Copies, moves and deletes run in a separate worker process with a journal on disk. Kill the app, pull the plug, reboot: the operation resumes. Data is written to a `.leviathan-part` file and renamed only when complete. A move across volumes deletes the source only after the copy is verified. Deletes on a share go to the share's own `#recycle` folder. Every destructive action can be undone.
4. **Crashy things live in their own process.** Shell extensions and preview handlers run in `Leviathan.ShellHost`; ffprobe, thumbnails and contact sheets in `Leviathan.Media`. A misbehaving extension or a corrupt video restarts that one process and the file is set aside. It never takes the window down.
5. **Everything is diagnosable.** Unhandled exceptions, hangs and native crashes write a crash bundle with the stack (linked to the exact commit), the last things you did and the surrounding log. A flight recorder keeps the recent past in memory.
6. **Long paths, odd names, huge folders and 100 GB files are normal.** They are test inputs, not edge cases.
7. **Speed is a feature with numbers.** Budgets are written down (first rows of a 10,000-item folder under 100 ms, a new tab under 150 ms and so on) and a benchmark gate checks them. The ones currently missed are listed under [Known gaps](#known-gaps-and-honest-limits).

### How it is different

|  | Explorer | Files | Leviathan |
| --- | --- | --- | --- |
| A sleeping or dead share | Window hangs | Can stall | Fails fast, retries, only that tab is affected |
| Copy survives a crash or reboot | No | No | Yes, journaled and resumed |
| Delete on a NAS | Permanent | Permanent | Moves to the share's `#recycle`, undoable |
| Reviewing hundreds of videos | Open each one | Open each one | Triage mode, one key per decision |
| Where did my space go? | Properties, one folder at a time | No | Treemap space map, resumable on 1 TB shares |
| Compare and sync two folders | Third-party | No | Built in, dry run first |
| Colour tags that follow the file | No | Yes | Yes, and they survive renames and moves |

Explorer and Files are good programs and Leviathan owes Files a lot (see [Credits](#credits)). Total Commander and Directory Opus have long had power features on the desktop. Leviathan's bet is that the combination of the two, power tools plus a network-hardened engine on a modern Windows 11 UI, is worth building.

### Where it is at its best

- **A NAS that is not always awake.** Open a share that has spun down: the tab shows "waiting for the share", the rest of the app stays responsive, and the folder fills in when the disks wake.
- **Copying 50 GB to the NAS and walking away.** Close the lid, lose Wi-Fi, reboot. The queue is still there in the Operations panel and carries on. The status bar shows speed, time left and what is waiting.
- **Clearing a backlog of 30,000 untriaged videos.** Save an inbox over a share, work through 1,000 at a time, see "612 / 1,000 this session, 4,212 of 31,880 triaged". Discards are soft deletes, so nothing is gone until you purge.
- **Finding what is eating the disk.** Press Ctrl+Shift+M on a drive or a share. The treemap fills in while the scan runs, and a rescan of a 1 TB share only revisits folders that changed.
- **Keeping a laptop and a NAS in step.** Compare two folders by name, size and date or by checksum, see left-only, right-only and newer on either side, choose mirror, two-way or update-only, and read the dry run before anything happens. Save the pair and re-run it with one click.
- **Spring-cleaning duplicates.** Exact duplicates are found by size, then a hash of the first and last megabyte, and only then a full hash, so most files on a share are never read in full. Lookalike images and re-encoded videos are found by perceptual hash. Auto-select rules keep the best copy.
- **Folders full of badly named files.** Bulk rename has a live preview, regex, numbering, case, trimming and tokens like `{date:yyyy-MM-dd}`, `{resolution}` and `{duration}`. One undo reverses the whole batch.
- **Working across several places at once.** Split a tab, press F5 to copy to the other pane or F6 to move. Save tab sets as workspaces and switch between them.
- **Mixed estates.** SFTP and FTP servers, NFS mounts, cloud sync folders, zip and 7z archives and even the registry browse like folders.

### Built-in tools

**Triage** is the reason Leviathan exists. Press `T` on a selection or a folder and the window becomes a full-screen player with a slim queue beside it. Each file starts partway in to skip the intro, the next one is already buffered, and one key keeps or discards. Keep can move the file to a folder you chose, or tag it. Discard is a soft delete with Ctrl+Z to bring it back. The aim is under 10 seconds per video, without touching the mouse. You can also skim, scrub on hover, and see a contact sheet. Every key can be remapped.

Triage can optionally learn from your decisions: give a discard a reason ("too short", "seen it"), and after enough examples it shows a quiet **Keep 69%** or **Discard 88%** hint, coloured by confidence, with the reasons it based it on. It is off by default, runs on your PC, never decides for you, and can ask a Stash server about a file if you point it at one.

**Space map** is a WinDirStat-style view in a tab. A sortable tree on the left, a squarified treemap on the right coloured by file type or by age. Selecting in one highlights in the other. Double-click a rectangle to zoom in. Scans run in the worker and stream results; the last scan is cached so reopening is instant.

**Compare and sync** compares two folders (or the two panes of a split tab) and offers mirror either way, two-way with conflict flags, or update-only. Deletions on the target go to the Recycle Bin or the share's `#recycle`. A dry run is always shown first, and saved pairs live in Favorites.

**More tools**

- **Duplicate finder** (exact and lookalike), with rules for which copy to keep.
- **Bulk rename** with a live preview and one-step undo.
- **Search** with a real syntax (`size:>1gb ext:mp4 modified:lastweek tag:green`), saved searches, an instant in-memory name index, and optional use of [Everything](https://www.voidtools.com/) when it is installed.
- **Colour tags**, kept in an NTFS alternate data stream so they travel with the file, plus a local index for "show me everything tagged red". Tagging does not change a file's modified time.
- **Archives**: browse zip, 7z, rar (read-only), tar, gz and iso as folders; extract and compress as queued jobs; checksums (MD5, SHA-1, SHA-256, SHA-512, xxHash3, CRC32) and verification.
- **Command palette** (`Ctrl+Shift+P`) for every command, and a go-to palette (`Ctrl+P`).
- **Terminal drawer**, **Open in editor**, and **Copy path** in a dozen forms.
- **Registry explorer**, quick copy/move targets on keys 1 to 9, elevated operations through a small helper (only that one action runs as admin) and a Diagnostics view of crash reports.
- **Preview pane** for images, video, audio, text, Markdown, fonts and anything with a Windows preview handler.

### Dependencies

Leviathan stands on a lot of other people's work. Each is used under its own licence; the full list with licences is in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), and versions are pinned in [Directory.Packages.props](Directory.Packages.props).

| Area | What it uses |
| --- | --- |
| UI | [Windows App SDK](https://github.com/microsoft/WindowsAppSDK) (WinUI 3), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) |
| Windows APIs | [CsWin32](https://github.com/microsoft/CsWin32) source-generated bindings |
| Data | [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) (WAL mode) |
| Process communication | [StreamJsonRpc](https://github.com/microsoft/vs-streamjsonrpc) over named pipes |
| Video playback | [LibVLCSharp](https://code.videolan.org/videolan/LibVLCSharp) and the LibVLC libraries |
| Video information | [ffprobe](https://ffmpeg.org/) from an FFmpeg build you install (see [Getting started](#getting-started)) |
| SFTP and FTP | [SSH.NET](https://github.com/sshnet/SSH.NET), [FluentFTP](https://github.com/robinrodricks/FluentFTP) |
| Archives | [7-Zip](https://www.7-zip.org) (`7z.dll`) through SevenZipSharp |
| Preview | [Markdig](https://github.com/xoofx/markdig) for Markdown |
| Search (optional) | The [Everything](https://www.voidtools.com/) SDK, if you have Everything installed |
| Installer and updates | [Velopack](https://velopack.io) |
| Logging and tracing | Microsoft.Extensions.\*, [OpenTelemetry .NET](https://github.com/open-telemetry/opentelemetry-dotnet) |
| Tests | [xUnit v3](https://xunit.net), [FlaUI](https://github.com/FlaUI/FlaUI), [BenchmarkDotNet](https://benchmarkdotnet.org), [Samba](https://www.samba.org) and [Toxiproxy](https://github.com/Shopify/toxiproxy) in Docker for the network lab |
| Icons | [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons), [Font Awesome Free](https://fontawesome.com) |

---

## Getting started

### Install it

You need **Windows 11** (22H2 or newer, 64-bit). Nothing else: the app is self-contained and brings its own .NET.

1. Go to the **[Releases page](https://github.com/brett-baker/Leviathan/releases)** and open the newest release. Betas are marked "Pre-release".
2. Download **`LeviathanApp-win-Setup.exe`** and run it. It installs for your user, with no admin prompt.
   Prefer not to install? **`LeviathanApp-win-Portable.zip`** runs from any folder.
3. The installer is not yet code-signed, so Windows SmartScreen may say "unknown publisher". Choose **More info, Run anyway**. Signing through [SignPath](https://signpath.org) is set up and switches on once the project's application is approved ([docs/signing.md](docs/signing.md)).
4. Start **Leviathan**. Type a folder (`C:\Users`, `\\diskstation\media`) in the address bar and press Enter.

Updates: Leviathan checks the release page when it starts (Settings, Advanced, "Look for updates"; you can switch it off, or choose stable or beta releases) and offers to update. **Check now** does it on demand.

### Two optional extras

- **Video details and triage:** Leviathan reads video information with `ffprobe`. Install an FFmpeg build (for example `winget install Gyan.FFmpeg`) so `ffprobe` is on your PATH, or point Settings at its folder. Without it everything else works, but video columns and triage details are empty.
- **Faster search:** install [Everything](https://www.voidtools.com/) and Leviathan will use it to narrow local name searches. Without it, a built-in index does the job.

### First five minutes

- `Ctrl+T` new tab, `Ctrl+\` split the tab, `F5` copy / `F6` move to the other pane.
- `Ctrl+Shift+P` opens the command palette: type what you want and see its shortcut.
- Add a share under **Network** in the sidebar, or type its address.
- Select some videos and press `T`. Space plays, the arrow keys jump, `Enter` keeps, `Delete` discards and `Down` skips. `Ctrl+Z` takes the last decision back.
- Right-click a drive, share or folder and choose **Space map of this folder**.
- Open the **Operations** panel from the status bar to see copies in progress, pause them or let them resume after a restart.

Everything Leviathan stores lives under `%LOCALAPPDATA%\Leviathan` (settings, tags index, job journal, logs, crash bundles). To try it without touching your real settings, start it with the environment variable `LEVIATHAN_DATA_DIR` set to an empty folder.

### Build it from source

1. Install **Visual Studio 2026** (version 18.x) with the **.NET desktop development** and **WinUI application development** workloads. That brings the **.NET 10 SDK**, which the solution needs (Visual Studio 2022 cannot open .NET 10 projects). `dotnet --list-sdks` should show a `10.0.1xx` line.
2. Clone the repository and open `Leviathan.slnx`. Choose the **x64** platform.
3. Set **Leviathan.App** as the startup project and press **F5**. The app starts the worker next to it.
4. **Test, Run All Tests** runs the whole suite.

Or from a terminal:

```powershell
dotnet build Leviathan.slnx -p:Platform=x64
dotnet test Leviathan.slnx -p:Platform=x64
dotnet run -c Release --project tests/Leviathan.Benchmarks -p:Platform=x64 -- --gate   # performance budgets
dotnet run --project tools/Leviathan.Diag -- last                                      # latest crash report
```

If a running Leviathan locks the build output (errors like MSB3026), close the app first.

---

## Architecture

Leviathan is several processes, not one. The window can crash and your copy carries on; a shell extension can crash and the menu still opens.

| Process | Job | If it dies |
| --- | --- | --- |
| **Leviathan.App** | The window: tabs, views, view models, preview | Workers keep going; on restart it reattaches and restores your session |
| **Leviathan.Worker** | Copy, move, delete, sync, scans; the journal | Journal replay: each file resumes or rolls back |
| **Leviathan.Media** | ffprobe, thumbnails, contact sheets, perceptual hashes | Restarts; the bad file is quarantined |
| **Leviathan.ShellHost** | Third-party context-menu and preview handlers (COM) | The menu shows built-in items; the failing handler is noted |
| **Leviathan.Elevated** | One admin-only action at a time | Nothing else is elevated |

They talk over named pipes (JSON-RPC), restricted to your Windows account. File data never crosses the pipe: workers read and write files themselves.

### The projects

| Project | What it does |
| --- | --- |
| `src/Leviathan.App` | The WinUI 3 application: windows, controls, XAML, wiring |
| `src/Leviathan.ViewModels` | Everything the UI decides, with no WinUI references so it can be unit-tested: tabs, selection, commands, triage, tags, search, settings, learning |
| `src/Leviathan.Core` | Locations and paths, natural sort, the location-provider model, error classification, share health |
| `src/Leviathan.Contracts` | The IPC contracts shared by the UI and the workers (versioned) |
| `src/Leviathan.Engine` | Job scheduler and host, journal, process supervision, folder-size service |
| `src/Leviathan.Worker` | The file-operations process |
| `src/Leviathan.Media`, `Leviathan.Media.Core` | The media process, and the probe, thumbnail and hash logic it hosts |
| `src/Leviathan.Playback` | The video engine (LibVLC) behind a small interface |
| `src/Leviathan.ShellHost` | Out-of-process shell extensions and preview handlers |
| `src/Leviathan.Elevated` | The tiny helper for admin-only actions |
| `src/Leviathan.Interop` | Win32 and COM, source-generated and hand-written, behind interfaces |
| `src/Leviathan.Providers.Local` | Local disks and SMB shares (fast streaming enumeration) |
| `src/Leviathan.Providers.Remote` | SFTP, FTP and FTPS |
| `src/Leviathan.Providers.Archive` | Archives browsed as folders |
| `src/Leviathan.Providers.Cloud` | Detection of cloud sync folders |
| `src/Leviathan.Search.Core` | The query parser, matcher and name index |
| `src/Leviathan.SpaceMap.Core` | Scanning and treemap layout |
| `src/Leviathan.Data` | SQLite stores and migrations |
| `src/Leviathan.Ipc` | JSON-RPC over named pipes |
| `src/Leviathan.Diagnostics` | Flight recorder, JSON logs, crash bundles, the UI-stall watchdog |
| `tools/Leviathan.Diag` | `leviathan-diag`, the crash-report command line |
| `tools/*.ps1` | Release, packaging, sample media and UAT fixture scripts |
| `tests/*` | One xUnit suite per project, shared fakes in `Leviathan.Testing`, benchmarks, chaos tests and a UI test project |
| `docker/` | The Samba and Toxiproxy network lab for the integration and chaos tests |

A few rules shape the code, and they are worth knowing before you change anything:

- **Providers stream.** Listing a folder yields batches; nothing materialises a whole folder before showing it.
- **Every dependency and every Win32 or COM surface sits behind a small interface** with an in-memory fake in `tests/Leviathan.Testing`, so logic can be tested without a disk, a network or a clock.
- **Failures are classified** (transient or permanent) so callers know whether to retry. A cancelled listing never looks like an empty folder.
- **Time goes through `TimeProvider`; the file system through `IFileSystem` or a Leviathan interface.**

### Documents

| Read | For |
| --- | --- |
| [docs/spec.md](docs/spec.md) | The specification: every feature, the budgets, the decisions log |
| [docs/decisions.md](docs/decisions.md) | Decisions made while building, one line each, with the reason |
| [docs/build-plan.md](docs/build-plan.md) and `docs/phase-*.md` | The phases, what each delivered and what is unverified |
| [docs/releasing.md](docs/releasing.md) | How a release is cut |
| [docs/uat/](docs/uat/README.md) | Walk-through test playbooks for people, and the fixture folders they use |
| [docs/backlog.md](docs/backlog.md) | What was parked on purpose |

---

## Contributing

Leviathan is GPL-3.0 and meant to be forked, changed and improved. You do not need a NAS to help, though one makes some work easier.

**Ways to help, roughly from easiest**

- **Try it and report what happens.** Especially on a NAS that is not a Synology (QNAP, TrueNAS, a Linux Samba box, a Windows share). Say what you did, what you expected and what happened. If it crashed, attach the report: run `dotnet run --project tools/Leviathan.Diag -- last` or zip the folder under `%LOCALAPPDATA%\Leviathan\crashes`.
- **Walk a playbook.** [docs/uat](docs/uat/README.md) has step-by-step test walk-throughs with expected results, built on fixture folders that `tools/New-UatFixtures.ps1` creates. Tell us where reality and the page disagree.
- **Look at it by eye.** Many windows and pages were built and tested but never judged on screen: layout, wording, colour, feel. A screenshot and a sentence is a real contribution.
- **Pick something from [docs/backlog.md](docs/backlog.md).** It lists work that is open on purpose, including some that is waiting for the right machine or server (the NTFS change-journal indexer, FTPS and NFS against real servers, the Everything SDK against a real Everything).
- **Write code.** Open an issue first for anything large so we can agree the shape. For small fixes, send the pull request.

**Before you send a pull request**

1. `dotnet build Leviathan.slnx -p:Platform=x64` has no warnings in `src/` (warnings are errors there).
2. `dotnet test Leviathan.slnx -p:Platform=x64` passes. A bug fix comes with a test that fails without it; new behaviour has tests.
3. Nothing touches the disk, shell, COM or network on the UI thread.
4. The app starts and the change works when you try it by hand. Say what you checked.
5. One change per pull request, with an imperative summary line and a line on why.

**Where things go**

- Tests: one project per production project; plain `Assert`, names like `Method_State_Expectation`. Use the fakes in `tests/Leviathan.Testing` (`FakeLocationProvider`, `FaultInjectingLocationProvider`, `ManualTimeProvider`) rather than writing new ones. Network tests use the Docker lab (`docker/README.md`) and skip with a reason when it is not running. Never point a test at a real share.
- Code ported from other projects: check its licence header and record the file in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- A new package needs a reason: actively maintained, widely used, compatible licence, works with .NET 10 and trimming. Pin it in `Directory.Packages.props`.
- Decisions the spec does not cover: one line in `docs/decisions.md`.

**A note on how this was built.** Much of Leviathan was written with Claude Code, working from the specification in `docs/spec.md` and the house rules in [CLAUDE.md](CLAUDE.md), one reviewed slice at a time. The specification and the tests are the contract. Human review, especially by people who use it differently from its author, is exactly what the project needs.

---

## Known gaps and honest limits

- **Two performance budgets are missed.** Cold start to the first folder is about 0.9 s (budget 0.6 s) and idle memory with ten tabs is 262 to 274 MB (budget 250 MB). Both are explained in [docs/phase-5-budgets.md](docs/phase-5-budgets.md). The NAS speed budgets were measured only against a lab share, not widely.
- **Windows 11, 64-bit only.** There is no Windows 10 support. It is a standalone app: it is not the default file manager and does not replace Win+E or the Open and Save dialogs.
- **Unsigned for now.** SmartScreen will warn until code signing is approved.
- **Search on a huge local disk** starts with a background crawl; reading the NTFS change journal for instant results is parked until it can be tested on an elevated machine.
- **Not yet verified against real servers:** FTPS, NFS (needs Windows' Client for NFS), and the Everything SDK. They have unit and lab tests but have not met the real thing.
- **Playback** uses LibVLC. Codecs LibVLC does not play will not play in triage.
- **No telemetry, no localisation, no Store listing.** English only.
- **Many windows have never been looked at by a second pair of eyes.** See [Contributing](#contributing).

## Credits

- **[Files](https://github.com/files-community/Files)** and the author's [fork](https://github.com/brett-baker/Files) (MIT and MPL-2.0) are the model for the shell integration and the starting point for several pieces: cloud-drive detection, the shell context-menu approach, file associations, the New menu catalogue and the bundled 7-Zip libraries. Each file adapted from it is listed with its original path and licence in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md); MPL-2.0 files keep that licence for their contents. If you port more, add a row to that table in the same commit.
- **[7-Zip](https://www.7-zip.org)** by Igor Pavlov (LGPL; the unRAR code restricts re-creating RAR compression, so rar is read-only).
- **[VideoLAN](https://www.videolan.org)** for LibVLC, **[FFmpeg](https://ffmpeg.org)** for ffprobe, **[Velopack](https://velopack.io)** for installs and updates, **[SignPath Foundation](https://signpath.org)** for free code signing.
- **[Everything](https://www.voidtools.com/)** by voidtools, **WinDirStat** and **Total Commander**, whose ideas Leviathan borrows from and whose users it hopes to meet halfway.
- **Fluent UI System Icons** (Microsoft, MIT) and **Font Awesome Free** (CC BY 4.0).
- Every package in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licence

Leviathan is free software under the [GNU General Public License, version 3](LICENSE). Third-party components keep their own licences; they are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Privacy and code signing

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. The one exception is the update check: if "Look for updates" is on (Settings, Advanced; it can be switched off), it asks the GitHub release page whether a newer version exists, which sends nothing but the request itself. Shares, servers and cloud drives are contacted only when you open them. Triage learning, if you turn it on, keeps its data on your PC; a Stash server is contacted only if you add one.

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org). Only binaries built from this repository by the GitHub Actions release workflow are signed ([docs/signing.md](docs/signing.md)).

- **Committers and reviewers:** Brett Baker ([@brett-baker](https://github.com/brett-baker)).
- **Approvers:** Brett Baker ([@brett-baker](https://github.com/brett-baker)).
