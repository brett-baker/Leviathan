# UAT: D Space map (the Space tab of the status hub)

**Goal:** see where the space went in a folder, drive or share, and get from the picture to the file in the file list.
**Built in:** Phase 4 slices D1–D5, reworked in December 2026 into one map in the hub (docs/space-map-plan.md), spec §14.
**Time:** about 10 minutes.

## Setup

1. Build the fixtures: `.\tools\New-UatFixtures.ps1` (the `15-search` folder has files of many kinds, three-year-old ones, a hidden file, an empty folder and a 3 GiB sparse "disk image").
2. Start the app from Visual Studio (F5) with `LEVIATHAN_DATA_DIR` = `D:\Playbooks\data`.

## Steps

| # | Do | Expect |
|---|----|--------|
| 1 | In a tab on `D:\Playbooks\uat`, press **Ctrl+Shift+M** (or right-click a folder → "Space map of this folder"). | The status hub slides up on its **Space** tab; the map fills in while the scan runs, and the line above it says "Scanning…". |
| 2 | Look at the map. | One shaded "cushion" per file, sized by bytes; the 3 GiB disk image is by far the biggest. Each big file type has its own colour; the legend underneath lists them with size and share. |
| 3 | Click a rectangle of a file in a subfolder. | The file list goes to that folder and selects the file and scrolls it to three rows below the top of the list, clear of the hub; the rectangle is outlined. A file near the end of the list can still reach the top, because the list gets extra room under it while the hub is open. |
| 4 | Click a file in the file list, then Ctrl+click or Shift+click more. | Each selected file's rectangle is outlined on the map (a selected folder outlines everything under it). |
| 5 | Open a subfolder in the file list (double-click it). | The map zooms to that folder at once, with no new scan. Go up again: it zooms back out. |
| 6 | Click an entry in the legend. | Every other type fades; click it again to bring them back. |
| 7 | Hover a rectangle. | A tooltip shows its path and size. |
| 8 | Press Ctrl+\ to split the tab, pick a different folder in each pane, click between the panes. | The map redraws for the pane that has focus. |
| 9 | Close the hub and open it again on the Space tab. | The finished scan is shown at once; **Rescan** lists everything again. |
| 10 | [lab] Map a real share (a dedicated test share, never Y:, Z: or `\\192.168.1.10`), close the hub half way, open it again. | The scan continues, listing only folders not yet listed. |

## Look at (tests cannot judge these)

- The picture itself: how it compares with WinDirStat, colours in light and dark mode, readability of the legend.
- Whether the map and the file list feel linked, and the hub at different heights.
- Speed on a big folder (try `C:\Tools` or another large folder): the first picture should come within a second.

## Known edge cases

- There is no separate window any more, and no colour-by-age, size filter or delete/tag from the map (recorded in docs/decisions.md).
- Cloud placeholders count as 0 bytes. Hard links are counted per name, not once.
- Small items of a folder share one block; clicking it goes into that folder.
- A folder deeper than the scan has reached is not zoomed to until the scan lists it; the map shows the scanned root meanwhile.
- A file you select that the map does not hold (scan not there yet) is simply not outlined.
- Not seen on screen by the author: layout, colours and the click-to-select path need your eyes.

## Result

Pass / fail / notes, and anything to tweak.

## Clean up

```powershell
Remove-Item -Recurse -Force "D:\Playbooks\data"
```
