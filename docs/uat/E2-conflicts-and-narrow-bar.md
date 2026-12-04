# UAT: name clashes and the narrow command bar

**Goal:** a copy or move that meets files with the same name can be answered where you are, and a narrow window keeps the action buttons.
**Built in:** December 2026 (Settings > Operations; spec §12.4; docs/decisions.md).
**Time:** about 10 minutes.

## Setup

1. Build the fixtures: `.\tools\New-UatFixtures.ps1` (`05-conflicts\source` and `05-conflicts\destination` hold the same names with different content, sizes and dates). Add a few files that exist only in `source` so there is something that does not clash.
2. Start the app from Visual Studio (F5) with `LEVIATHAN_DATA_DIR` = `D:\Playbooks\data`. Never use Y:, Z: or `\\192.168.1.10`.

## Steps

| # | Do | Expect |
|---|----|--------|
| 1 | Settings > Operations > When a file already exists. | Name clashes (Ask me / Use the default). With Ask me the two How-to-ask boxes are enabled and Default is greyed; with Use the default it is the other way round. |
| 2 | Set Ask me, tick In a dialog only. Copy `05-conflicts\source` into `destination` (paste). | The conflict dialog opens at once, before anything is copied, listing the clashes. The Operations tab does not pop up. |
| 3 | Choose Keep both and Continue. | The job finishes; the old files are untouched and the new ones are named "name (2)". |
| 4 | Tick At the progress bar (with or without the dialog) and repeat with the extra new files. | The files that do not clash are copied first. The job then pauses ("Needs an answer"), the progress strip opens by itself, and under the job's card is a bar: "N conflicts", a drop-down of rules (starting on your default), Apply and Details…. |
| 5 | Pick Replace in the drop-down and click Apply (try Details… too: it opens the dialog). | The clashing files are replaced; the job finishes. |
| 6 | Untick both and repeat. | The job waits (asking before it copies anything); the Operations tab comes up with the same choices on the job's row. |
| 7 | Set Use the default + Skip and repeat. | No question at all; clashing files are left alone, the report says so. Try Replace and Keep both too. |
| 8 | Narrow the window slowly with a file selected. | First the colour dots fold into one Tags button (its menu lists the same tags and tags the selection). Only when it is still too narrow do the action buttons go into the "…" menu. |

## Look at (tests cannot judge these)

- Wording of the three ways of asking, and whether the pause at the progress bar is easy to notice.
- That the clash bar under the progress card reads well and fits at narrow widths; that the dialog is wide enough (no cut-off buttons).
- The Tags button's look and place (the menu dots should match the dots in the bar); the window width where the dots fold.

## Known edge cases

- Only "At the progress bar" copies the non-clashing files first; the other ways ask before anything is copied. After the answer the bar restarts from 0 for the clashing files.
- A restart while the job waits asks again; files already copied are not touched.
- Per-file choices and Compare are only in the dialog ("Resolve conflicts…").
- The dialog is not shown while another conflict dialog is open; that job waits on its Operations row.
- Not seen on screen by the author.

## Result

Pass / fail / notes.

## Clean up

```powershell
Remove-Item -Recurse -Force "D:\Playbooks\data"
```
