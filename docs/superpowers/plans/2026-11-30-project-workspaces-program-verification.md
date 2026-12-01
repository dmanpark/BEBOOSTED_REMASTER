# Project Workspaces program: verification

Plan: `docs/superpowers/plans/2026-11-30-project-workspaces-program.md`. One section per slice gate.

## Slice A (2026-11-30)

Head at the gate: `d8361e4` (captures), code through `72a91b3` (A6).

| Step | Result |
|---|---|
| `dotnet format BeBoosted.slnx --verify-no-changes` | exit 0 |
| `dotnet build BeBoosted.slnx -warnaserror` | 0 warnings, 0 errors |
| BeBoosted.Tests | 1589 passed, 0 failed |
| BeBoosted.Desktop.Tests | 2247 passed, 0 failed, 25 skipped (2272) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-A-551594bd`. Main window after 4.9 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards`. |
| Captures | `ProjectWorkspacesSliceACaptureTests` (opt-in; 3 skip without `BEBOOSTED_SCREENSHOT_DIR`, 3 pass with it), data from `WorkspaceSeed.Populate` on `TestShell` services. Files in `docs/implementation/screenshots/PW-A/`. |

### Captures compared with the frames

| Capture | Frame | Matches | Differs |
|---|---|---|---|
| `A1-board-1440x960.png` | A1 | Header with the 3px accent bar beside the title and the overflow; 220px rail with `Board` selected; toolbar (search, `All`/File chips with accent dots, `DRIVE` badge on Lab Drive, `Add`); `PINNED` row with pin glyphs; 4-column folio grid; document bodies show the original filename in mono; links show the domain; footer File name and mono date; right column `THIS PROJECT`. | Pinned order shows "Spec sheet v2" before "Final truss design" although the seed pins the truss first (see finding 1). Image thumbnails are empty (finding 2). Area chip, status and target date are Slice B. Right column empty: the seed has no tasks until Slice C. |
| `A1-board-1280x800.png` | A1 | 3 columns of ~216px; same structure. | The chip row overflows: the Lab Drive chip is cut and its badge hidden, with a horizontal scroll indicator under the chips (finding 3). |
| `A2-search-card-menu-1440x960.png` / `-1280x800.png` | A2 | Query `es`: `3 CARDS MATCH`; pinned row hidden; the pinned card keeps its glyph in the grid; clear (×) in the field; card menu `Rename`, `Pin`, `Move to…` (disabled: Photos has no groups), `Remove`; no `Open source` on an ordinary card. | The menu renders at the window's top-left: headless `ContextMenu.Open` places it there; contents are correct. |
| `A3-add-flyout-1100x720.png` | A3 (flyout only) | `Add to which File?`; Reference preselected; Photos; Lab Drive with `DRIVE` and `Synced from Drive. Add files there.`; `New File…`; `Document` `Link` `Note` `Image`. | Add actions are text buttons (the app has no icons for these kinds). The Lab Drive row is not visibly dimmed, though it can't be chosen (finding 4). |

### Findings (none blocks the gate)

1. **Pinned order in captures.** `TestShell`'s clock is fixed, so both seeded pins get the same `PinnedAt` and the tie falls to `AddedAt`. With a real clock the two pins differ and order correctly. Deferred (A3 review minor).
2. **Empty thumbnails in captures.** The in-memory storage double holds no bytes, so image cards have no path to decode. Real-profile seeding imports real PNGs. Capture limitation, not a product defect.
3. **Chip row at 1280 and below.** The chips scroll horizontally; the last chip is cut. No frame covers this width. For the owner.
4. **Disabled linked row in the Add flyout** is not dimmed like frame A3. Minor.
5. **Right column empty text.** `Nothing in this project yet.` (Frame 05's existing text for no tasks) now sits beside a Board full of cards and reads as wrong. For the owner.
6. **Copy outside the table** (A6), waiting for the owner: `That search didn't run. The cards shown are from before it.`; `'{title}' isn't where it was. Sync the File to see where it went.` (Frame 06 and the Desk say `The stored file for '{Title}' is missing from disk.` for the same case); `That File's groups couldn't be read.`; `That File couldn't be read.`

Gate: **green**.
