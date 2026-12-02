# Space map in the status hub: plan

Brett's brief: WinDirStat-quality picture; the Space tab uses the whole slide-up panel; the file list is the only navigation (no
second list); no "Open space map" button or separate window; linked selection both ways; a colour per file type with a legend;
in split view it draws the active pane. Spec §14 and §16.1 are updated to match.

Decisions (agreed with Brett, "go with your recommendations"):

- Every file under the folder shown is a rectangle (recursive scan by the existing `SpaceScanner`, cached per location), not just
  the items one level down.
- The map's zoom is the folder shown in the active pane. Navigating in the file list zooms the map without a rescan while the
  folder is inside the scanned root; a folder outside it starts a new scan.
- Clicking a rectangle navigates the list to the file's folder (if not already there) and selects the file.
- Colour by file type: the biggest extensions each get their own colour, the rest are grey; the legend lists them.

## Slices

- [x] 1. Picture: cushion shading, extension colours, legend strip (pure code in `SpaceMap.Core` / `ViewModels`, tests).
- [x] 2. The tab is the whole panel: recursive scan of the active pane's folder, follows navigation, status line, Rescan.
- [x] 3. Linked selection: list selection highlights the tile; a tile click selects in the list (navigating when needed); legend click highlights a type.
- [x] 4. Follow the active pane in split view; remove `SpaceMapWindow`, the Open space map button, and point Ctrl+Shift+M / the menu items at the tab; update spec and README.
