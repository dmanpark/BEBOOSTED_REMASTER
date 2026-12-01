# Project Workspaces mockups (2026-11-30)

Reference frames for `docs/superpowers/specs/2026-11-30-project-workspaces-design.md`.
Generated from `docs/design/2026-11-30-project-workspaces-mockup-prompts.md`.
Frames are references for layout, hierarchy and state. Where a frame and the spec disagree, the spec and its Copy table win.

Rules for every frame:

- **Shell:** use the app's existing cream icon rail, window chrome and type styles. Ignore dark rails, Windows taskbars, wordmarks in the header, hamburger menus, and invented tabs or filters.
- **Project accent:** a 3px vertical bar beside the project title (owner, 2026-11-30). Not a rule under the header.
- **Status control:** the quiet `Active ▾` button from A1 and A2. Not a lime or green filled pill.
- **No progress rings or bars** anywhere (owner, 2026-11-30).
- **Checkboxes and status glyphs:** the app's existing checkbox, and C1's glyphs (lime check for Done, half-filled circle for In progress, empty circle for Planned).
- **Card data:** cards show only what the app stores. No rendered document pages, link descriptions, page counts or modified timestamps.
- Ellipses render as a period in several frames ("Move to.", "Another project."). The copy is `Move to…`, `Another project…`, `New File…`.

| File | Slice | Status | What it is the reference for | Ignore or correct |
|---|---|---|---|---|
| A1-board.png | A | Approved | Layout: header, section rail, toolbar, pinned row, 4-column grid, folio cards, right column. | PDF and DOCX bodies show the original filename in mono, not a rendered page. Link cards show the domain only. A document card's footer is the File name and date. Task rows use the app's checkbox, not dots. |
| A2-board-search-menu.png | A | Generated | Search state: `3 CARDS MATCH`, pinned row hidden, the card context menu. | `Open source` appears only on linked cards; this image card is ordinary. |
| A3-board-add-flyout.png | A | Generated | The flyout only: "Add to which File?", last-used File preselected, the disabled Drive row with its sentence, `New File…`, the four add actions. | Everything around the flyout (rail, sidebar listing Files, cards, the "Rivermere High" chip, 2025 dates). Follow A1. |
| B1-projects-index.png | B | Generated | Area groups with counts, accent edges on cards, the dimmed `PAUSED` card, the collapsed `Done · 3` row. | The dark rail. `New project` keeps the app's existing button style. |
| B2-move-file.png | B | Generated | The File chip menu, the area-grouped target picker (Done projects absent, Paused tagged), the confirmation copy. | The page around them: its cards are Files with counts, which is not the Board. Menu and confirmation are successive states, not shown together. |
| B3-move-cards.png | B | Generated | Multi-selection (lime outline and check), the `4 SELECTED · Move to… · Clear` bar, the cascading picker: this project's Files, then Another project, then that project's Files and `New File…`. | Board/List/Timeline tabs and the Notes/PDFs/Links filters are invented; keep A1's File chips. Card footers with pages and timestamps. |
| C1-tracker-no-rings.png | C | Approved | The Tracker table, status glyphs, filter chips, `NOT YET`. Chosen over the ring variant. | The header's hamburger and wordmark. |
| C1-tracker-rings.png | C | Rejected | Kept for the record. Item statuses already show what is done; rings add a measure without helping decide what to work on. | |
| C2-item-panel.png | C | Generated | The item panel: segmented status, number field, spec text, evidence line, linked tasks with session counts, attached cards, `+ Attach card`. Selected row with a lime left edge. | In-progress glyph should be C1's half-filled circle, not a play icon. Dark rail, taskbar. |
| C3-task-editor-item.png | C | Generated | The `Item` field and its dropdown: `None`, groups by section, Done items last and dimmed. | Use the app's existing whole-task editor shell and Week view. |
| C4-completion-offer.png | C | Generated | The notice text and the `Mark "{item}" done` action on the Calendar toast. | No `Undo` on this notice: completion has no undo entry today, and unticking reverses it. The notice is 520px. It appears only when the completed task was the item's last open linked task, so in this frame the other Knight tasks must not be linked to Mycelium Knight. The surrounding Today screen is not the app's. |
| D1-sequence.png | D | Generated | Numbered steps, the expanded step with spec text and its linked task, the attached-card chip on step 03 (the spec now uses chips, not thumbnails). | Checked titles recede slightly. Dark rail, taskbar, filled status pill. |
| D2-log.png | D | Generated | `LATEST 28 kg · BEST 31 kg`, the add-entry row, dated entries with results and notes. | Filled status pill; the composer belongs to the app shell, not the center column. |
| D3-writing.png | D | Generated | The Writing section opening the note reader, `WRITING · EDITED NOV 28`, a margin question in lime wash. | The prose is placeholder, not Overgrome's story. The existing note reader and margin questions govern behavior. |
