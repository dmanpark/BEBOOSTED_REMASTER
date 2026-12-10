# BeBoosted Project Workspaces: GPT briefing and mockup prompts

This file has two parts.

- **Part 1** is a briefing for talking through the design with GPT. Paste it into a fresh chat on its own. It asks for critique, not images.
- **Part 2** is image prompts, used the same way as `docs/design/2026-11-06-mockup-prompts.md`: paste the **Style block**, then one **Screen prompt** under it, as a single message. One screen per request. Ask for 1440×960 landscape ("3:2 landscape"). If text comes out garbled, re-run with "render only the text in quotation marks; keep all other labels as short gray placeholder lines." Get one screen right before moving to the next.

Companion spec: `docs/superpowers/specs/2026-11-30-project-workspaces-design.md`. Screen letters match its slices (A Board, B narrow projects, C Trackers, D Sequence, Log and Writing).

Status (2026-11-30): A1 and both C1 variants are generated, and the owner chose C1 without rings. Rings are out of the design, so every prompt below is ring-free. Next: A2, A3, B1, B2, B3, then C2 to C4 and D1 to D3.

---

## Part 1 · Briefing for the design discussion

```
I'm designing a feature for BeBoosted, a Windows desktop planning app I build myself (C#, .NET 10, Avalonia). Act as a critical product-design partner. Push back, name gaps, propose alternatives. Don't compliment the design.

WHAT THE APP IS
A calendar-first planning desk for a student. The calendar takes most of the window. Tasks are captured (often through an AI chat), ranked by pairwise "which matters more" comparisons, and scheduled as sessions on the calendar. Each session ends with an outcome: Done, Needs more time, or Didn't happen. The app records planned vs actual time. There is deliberately no dashboard home screen, no habits, no streaks and no gamification.

HOW PROJECTS WORK TODAY
Project (a name and an accent color) → File (a "folio" of reference material; a File can mirror a Google Drive folder or a local folder) → Group (one level, optional) → Resource (a document, link, note or image). Tasks link to a project and nothing finer. My projects are broad: School, Internship, Personal. Opening a project shows its open tasks, upcoming sessions and a shelf of File folios. Opening a File shows a flat list of resources beside a reading pane.

THE PROBLEMS
1. Material is hard to reach: three levels deep, and it ends in a plain list.
2. Broad projects can't hold project-shaped work. My physics bridge has materials, a build procedure and load tests. My game, Overgrome, has areas, mobs and a story. A stock-trading bot has indicators and backtests. Right now all of that lives in task titles or loose notes.

DECIDED SO FAR
- Projects become narrow (one bridge, one game) and are grouped under Areas such as School and Personal. Each project has a status: Active, Paused or Done. Done projects collapse into one archive row.
- A project opens on a Board: every resource in the project as a card in a strict grid (not a free corkboard). Cards have custom names, can be pinned to a top row, and are searchable. Files become filter chips above the grid.
- Inside a project, the user adds sections of four fixed kinds and names them:
  - Tracker: named items, each with a status (Planned, In progress, Done, Dropped), one number with a per-section label ("Qty", "HP") and free-text spec.
  - Sequence: ordered steps with a done checkbox.
  - Log: dated entries with a numeric result ("Failure load, kg") and a note.
  - Writing: one long note.
- Tasks stay as they are. A task can optionally link to one Tracker item or Sequence step. The item then shows the calendar sessions finished on its tasks, like "4 sessions · 5 h 30 · last Tue, Nov 24".
- One prominent number per Tracker item. Secondary values (a mob's damage) live in its spec text.
- Synced cards (from Google Drive or a local folder) can be renamed; the custom name survives sync.
- Logs show only "Latest" and "Best", no trend line.
- Files can move between projects; that is how a broad project gets split into narrow ones.
- No progress display of any kind: no percentages, no rings. Item statuses already show what is done.
- Cards can move one at a time or as a multi-selection to another File or project, because one broad File often holds material for several new projects.
- An item's status stays manual and separate from tasks and sessions. When I finish the last open task linked to an item, the completion notice offers "Mark Spore Crawler done", and ignoring it changes nothing.
- It must not become Notion: no custom fields, databases, views or formulas.

VISUAL LANGUAGE
"Academic workbench": cream background, paper-white working surfaces, graphite text, highlighter lime only for active states and progress, muted project accent colors, a monospace font for times and labels, a serif only for document titles. Cards and Files are the only elements with physical depth (a tabbed folio look).

WHAT I WANT TO THINK THROUGH
1. Is the one-click "Mark done" offer after the last linked task the right amount of help, or will it become noise I dismiss without reading?
2. Splitting a 40-card File by multi-selecting and moving: is that enough, or does it need something like "split this File" as its own flow?
3. What in this model will start to feel like Notion after a month of real use?

Start with the weakest part of this design.
```

---

## Part 2 · Style block (paste at the top of every image prompt)

This is the Reality Loop style block with one change: the Projects icon is the active one.

```
Create a high-fidelity, flat UI mockup of a Windows desktop productivity app called BeBoosted, as a clean screenshot, 1440×960 landscape, no device frame, no drop shadow around the window, no hands, no photos, no illustrations except where a screen prompt describes a thumbnail.

Visual system, follow exactly:
- Background: workbench cream #F2EEDB. Main working surfaces: paper white #FCFCF8.
- Text: graphite #20231F for primary text, pencil gray #73776E for secondary text and metadata.
- Accent: highlighter lime #C8F24A used ONLY for active states, progress, primary buttons and selected chips. Lime wash #EDF8C8 ONLY for AI-generated content. Never lime text on white.
- Project accents are muted: umber #C2803F, slate #7B8FA6, moss #8B9B6E, used as thin 3px edges or small dots, always subordinate to lime.
- Rules and borders: thin 1px graphite at 8–25% opacity. Never red.
- Typography: a geometric humanist sans (like Instrument Sans) for UI and titles; a monospace (like IBM Plex Mono) for dates, times, durations, counts, numbers and small uppercase labels; a serif (like Newsreader) only for card titles and document titles. Smallest text 11px. Headings are weight 600, not bold black.
- Geometry: modest corner radii 4–10px, no pills, generous whitespace, 4px grid, flat surfaces. Drop shadows appear only on drawers, popovers, side panels and the tactile "folio" cards.
- Folio cards: paper-white rectangles with a small index tab on the top-left edge and a faint second sheet offset 2px behind, like a manila folder seen from the front. Restrained, not cartoonish.
- Mood: academic workbench, calm, precise, slightly dense but clear. A serious planning desk, not a startup dashboard and not Notion.

Hard exclusions: no emojis, no gradients, no bright multicolor charts, no percentages, no streak counters, no mascots, no rounded bubbly cards, no red alerts, no dark mode, no progress rings.

App shell: a 52px icon rail on the left (brandmark at top; Calendar, Inbox, Projects icons, with Projects active and marked by a short lime bar; Settings at the bottom), and a collapsed chat composer strip along the bottom with a small lime square and the hint "Ctrl+J". There is no date top bar on Projects screens.
```

---

## A1 · Project page opened on the Board (Slice A)

```
Screen: a single project's page. Everything right of the icon rail belongs to this project.

Header row, 52px tall, full width, thin rule beneath: a 3px umber vertical edge, the title "Physics Bridge" (semibold, 18px), a small outlined chip "School", a quiet button "Active ▾", monospace pencil-gray text "DUE DEC 12". On the far right: a text button "Ask about this project" with a 10px lime square before it, and a "⋯" overflow button.

Below the header, three columns.

Left rail, 220px, cream background: a list of entries, each with a tiny line glyph on the left. "Board" is selected (paper-white fill and a 3px lime bar on its left edge). Under it: "Materials" (list glyph), "Build procedure" (numbered-list glyph), "Load tests" (small chart-axis glyph). At the foot of the rail, a pencil-gray "+ Section".

Center column, paper white:
- Toolbar: a search field with a magnifier and placeholder "Search this project". To its right, a row of filter chips: "All" (selected: lime fill, graphite text), "Reference" (umber dot), "Photos" (umber dot), "Lab Drive" (umber dot and a tiny monospace badge "DRIVE"). Far right: a primary button "Add" (lime fill, graphite text).
- A monospace label "PINNED", then two folio cards in a row.
- A thin rule, then a strict grid of folio cards: 4 columns, all cards exactly the same size (about 198×176px), 16px gutters, 24px of padding on each side of the center column, two full rows visible.

Every folio card: a monospace kind label in the top-left ("PDF", "IMAGE", "NOTE", "LINK", "DOCX"); a body area; a serif title of at most two lines; a footer with the File name in pencil gray and a monospace date. Pinned cards show a small graphite pin glyph in the top-right corner.

Pinned cards: "Final truss design" (IMAGE; body is a thumbnail of a pencil-drawn Warren truss on graph paper; footer "Photos · NOV 18") and "Spec sheet v2" (PDF; body shows the monospace filename "spec_sheet_v2.pdf"; footer "Reference · NOV 10").

Grid cards: "Grading rubric" (PDF, "rubric_physics2.pdf"); "Balsa supplier" (LINK, body shows "woodshop.example"); "Glue cure times" (NOTE, body shows two lines "PVA: clamp 30 min, full cure 24 h." and "CA: sets in 10 s, brittle."); "Joint test" (IMAGE, thumbnail of a small glued balsa joint on a cutting mat); "Gusset template" (PDF, "gusset_template.pdf"); "Truss calculator" (LINK, "calc.example/truss"); "Lab report outline" (DOCX, "lab_report_outline.docx"); "Load test 3" (IMAGE, thumbnail of a small bridge on a scale).

Right column, 280px, cream: a monospace header "THIS PROJECT". Under it, three task rows with round checkboxes: "Cut gussets" with monospace "TUE 3:00–4:30 PM"; "Load test 5" with "THU 4:00–5:00 PM"; "Write lab report §3" with "DUE DEC 10". Then a monospace header "UPCOMING" with two quiet session lines.

Lime appears only on: the rail's Projects marker, the Board entry's bar, the "All" chip and the "Add" button.
```

## A2 · Searching the Board, with a card's menu open (Slice A)

```
Same page as before ("Physics Bridge", Board selected), same layout, but:
- The search field contains "truss" with a small "×" to clear it.
- The PINNED row is hidden.
- The grid shows exactly three cards: "Final truss design" (IMAGE), "Truss calculator" (LINK), "Gusset template" (PDF).
- A pencil-gray monospace line above the grid: "3 CARDS MATCH".
- A context menu is open on "Final truss design": "Rename", "Unpin", "Move to…", "Open source", a thin separator, "Remove". Paper white, thin border, soft shadow, 13px text.

Everything else as before. Keep it calm: the search state should feel like the same screen, filtered.
```

## A3 · Add with All selected (Slice A)

```
Screen size 1100×720, cropped to the right half of the Board page for "Physics Bridge" with the "All" chip selected. The "Add" button has a flyout open beneath it, 300px wide, paper white with a soft shadow.

Flyout content, top to bottom:
- Small semibold heading "Add to which File?"
- Three radio rows: "Reference" (selected, umber dot), "Photos" (umber dot), "Lab Drive" (umber dot, tiny "DRIVE" badge, and pencil-gray text "Synced from Drive. Add files there."; this row is disabled).
- A pencil-gray text button "New File…"
- A thin rule, then four buttons in a row with small line icons: "Document", "Link", "Note", "Image".
```

## B1 · Projects index grouped by area (Slice B)

```
Screen: the Projects index. Header row 52px with "Projects" (semibold) on the left and a button "New project" on the right.

Body, cream, with groups. Each group has a monospace uppercase header with a count in pencil gray, then a row of project cards (280px wide, paper white, thin border, 3px accent edge on the left, name semibold 17px, a monospace meta line under it).

Group "SCHOOL  2":
- "Physics Bridge", umber edge, meta "3 open tasks · 2 Files", and on a second line monospace "DUE DEC 12".
- "Calc BC Unit 5", slate edge, meta "5 open tasks · 1 File".

Group "PERSONAL  2":
- "Overgrome", moss edge, meta "4 open tasks · 3 Files".
- "Stock Bot", slate edge, meta "1 open task · 1 File", the whole card at 55% opacity with a small monospace tag "PAUSED" in the top-right.

At the bottom, a single collapsed row spanning the width: a chevron and "Done · 3" in pencil gray.

No progress indicators anywhere on this screen.
```

## B2 · Moving a File to another project (Slice B)

```
Screen size 1100×720, cropped to the Board toolbar of "Physics Bridge" (School area). The File chip "Photos" has a context menu open: "Open File", "Rename", "Move File to…" (highlighted), "Delete". Beside it, a submenu flyout 280px wide titled "Move "Photos" to…", listing projects grouped by area with monospace uppercase headers: "SCHOOL": "Calc BC Unit 5"; "PERSONAL": "Overgrome", "Stock Bot" (with a small "PAUSED" tag). Done projects are not listed. "Overgrome" is hovered.

Below the flyout, a small confirmation card is shown as it would appear after clicking: text "Move "Photos" to Overgrome? Its documents move with it." and two buttons "Move" (lime) and "Cancel".
```

## B3 · Moving several cards to another project (Slice B)

```
Screen: the project page for "Physics 2 Notes" (area "School", slate edge), Board selected, "All" chip selected. This is a broad, older project being split up.

Four cards in the grid are selected: each has a 2px lime outline and a small filled lime check square in its top-right corner. The selected cards are "Truss forces worksheet" (PDF), "Bridge lab handout" (PDF), "Balsa strength table" (NOTE) and "Warren vs Pratt" (LINK). Other cards around them are unselected: "Ch. 6 momentum notes" (NOTE), "Kinematics quiz review" (PDF), "Lab safety form" (PDF), "Projectile sim" (LINK).

The toolbar's right side is replaced by a selection bar: monospace "4 SELECTED", a button "Move to…", and a quiet text button "Clear".

"Move to…" has a flyout open, 300px, paper white with a soft shadow. Top section with a monospace label "THIS PROJECT": "Lecture notes", "Labs". Thin rule. A row "Another project…" with a chevron, highlighted, and a submenu beside it: monospace "SCHOOL" with "Physics Bridge" (hovered) and "Calc BC Unit 5"; "PERSONAL" with "Overgrome". Beside "Physics Bridge", a third small list of its Files: "Reference", "Photos", and a pencil-gray "New File…".
```

## C1 · Tracker section: Overgrome's Mobs (Slice C)

Generated 2026-11-30 in two variants; the owner chose the one without rings (`C1-tracker-no-rings.png`). The prompt below is that version.

```
Screen: the project page for "Overgrome". Header: 3px moss edge, title "Overgrome", outlined chip "Personal", button "Active ▾", and on the right "Ask about this project" with its lime square, and "⋯".

Left rail 220px: "Board", "Areas" (list glyph), "Mobs" (list glyph, selected: paper-white fill and lime bar), "Story" (pen-nib glyph). "+ Section" at the foot.

Center column, paper white:
- Section header: "Mobs" (semibold 18px), a small monospace pencil-gray tag "TRACKER". On the right, filter chips "All" (selected, lime fill), "Planned", "In progress", "Done", and a quiet toggle "Show dropped".
- A table-like list with a monospace pencil-gray column header row: (blank) | "NAME" | "HP" (right-aligned) | "LAST WORKED" | "CARDS".
- Rows, 40px tall, thin rules between:
  1. Done glyph, "Spore Crawler", "40", "NOV 24", "2"
  2. In-progress glyph, "Mycelium Knight", "220", "NOV 27", "3"
  3. In-progress glyph, "Rot Hound", "85", "NOV 21", "1"
  4. Planned glyph, "Lantern Moth", "25", "not yet", "0"
  5. Planned glyph, "Fungal Queen (boss)", "1200", "not yet", "1"
  6. Done glyph, "Puffball Swarm", "15", "NOV 12", "0"
- Status glyphs: Done is a 12px circle filled lime with a graphite check; In progress is a 12px circle half-filled graphite; Planned is an empty 12px graphite circle.
- Under the last row, a pencil-gray "+ Add item".
- Numbers, dates and counts are monospace; names use the UI sans.

Right column 280px "THIS PROJECT": tasks "Animate Mycelium Knight attack" ("WED 7:00–8:30 PM"), "Balance Knight HP" ("DUE DEC 4"), "Write Act 2 forest dialogue" (no time).

There are no rings or progress indicators anywhere on this screen.
```

## C2 · Item panel: Mycelium Knight (Slice C)

```
Same Overgrome Mobs screen as C1, with the row "Mycelium Knight" selected (paper-white row with a 2px lime left edge). A 360px side panel covers the right column, paper white with a soft left shadow, close "×" at top right.

Panel content, top to bottom, 20px padding:
- Title "Mycelium Knight" (semibold 20px, editable look: a faint underline on hover is enough).
- A segmented control: "Planned" | "In progress" | "Done" | "Dropped", with "In progress" selected (lime fill).
- A small field labeled in monospace "HP" with the value "220".
- A monospace label "SPEC" and a plain multi-line text area: "Slow tank. Shield bash for 30. Releases a spore cloud on death (8 per second for 4 s). Weak to fire."
- A monospace evidence line in pencil gray: "4 sessions · 5 h 30 · last Thu, Nov 27".
- Monospace label "LINKED TASKS", then two rows: "Animate Mycelium Knight attack" with "2 of 3 sessions done"; "Balance Knight HP" with "1 session done".
- Monospace label "ATTACHED", then two mini folio cards side by side (120×96px): "Knight concept v3" (IMAGE, thumbnail of a rough pencil sketch of an armored mushroom knight) and "Knight moveset" (NOTE). Under them a pencil-gray "+ Attach card".
```

## C3 · Whole-task editor with the Item field (Slice C)

```
Screen size 1100×720. The whole-task editor as a centered modal over a dimmed Week view, 560px wide, paper white, soft shadow.

Fields, label on the left in pencil gray, value on the right in the UI sans: "Title" "Animate Mycelium Knight attack"; "Estimate" "1 h 30"; "Deadline" "Fri, Dec 4"; "Project" a chip with a moss dot "Overgrome"; "Item" a dropdown showing "Mycelium Knight", open.

The open dropdown list, 300px, paper white: monospace uppercase group headers. "MOBS": "Mycelium Knight" (checked), "Rot Hound", "Lantern Moth", "Fungal Queen (boss)". "AREAS": "Spore Caverns", "Rotwood". A thin rule, then "DONE" in pencil gray: "Spore Crawler", "Puffball Swarm", both dimmed. At the very top of the list, a pencil-gray option "None".

Bottom of the modal: "Cancel" and a lime "Save".
```

## C4 · The completion offer for a linked item (Slice C)

```
Screen size 1100×720, cropped to the Today list (paper white, centered) with the app's toast at the bottom center above the composer strip.

The row "Animate Mycelium Knight attack" has just been ticked: its checkbox is lime-filled with a graphite check and the title recedes slightly. Its project chip reads "Overgrome".

The toast: a paper-white bar, 520px wide, soft shadow, 4px radius. Left: the text "Completed "Animate Mycelium Knight attack"." Right: one quiet text button, "Mark "Mycelium Knight" done", and a small "×". There is no Undo button. No lime in the toast except a 3px lime left edge.
```

## D1 · Sequence section: Build procedure (Slice D)

```
Screen: the project page for "Physics Bridge" (header and rail as in A1), with "Build procedure" selected in the rail. Center column:
- Section header "Build procedure" (semibold 18px) and a small monospace tag "SEQUENCE".
- Eight steps, each a row with a two-digit monospace number, the round checkbox used across the app, and a title:
  "01" checked, "Cut balsa strips to 3/16 in"
  "02" checked, "Glue the bottom chords"
  "03" checked, "Cut gussets from the template", with one tiny attached card thumbnail labeled "Gusset template" (PDF) at the row's right end
  "04" unchecked and expanded, "Glue the gussets". Under it, indented: plain text "PVA, clamp 30 min. Wipe squeeze-out before it skins." and a linked-task line in pencil gray with a small chain glyph "Glue gussets · TUE 3:00–4:30 PM".
  "05" unchecked, "Assemble the side trusses"
  "06" unchecked, "Join trusses with cross members"
  "07" unchecked, "Cure 24 h"
  "08" unchecked, "Weigh, then log the load test"
- Checked boxes are lime-filled with a graphite check; checked titles stay graphite at full strength (they recede only slightly, 80% opacity).
- A pencil-gray "+ Add step" under the list.

Right column as in A1. No rings or progress indicators.
```

## D2 · Log section: Load tests (Slice D)

```
Screen: the project page for "Physics Bridge", "Load tests" selected in the rail. Center column:
- Section header "Load tests" (semibold 18px), monospace tag "LOG".
- Under the header, one monospace summary line: "LATEST 28 kg · BEST 31 kg".
- An "Add entry" row: a monospace date field prefilled "NOV 30", a title field with placeholder "What did you test?", a small number field with suffix "kg", and a quiet "Add" button.
- Entries, newest first, each with the date in monospace on the left, the title, and the result right-aligned in monospace, with a pencil-gray note on a second line:
  "NOV 26" "Test 4 · full bridge v2" "28 kg" note "Snapped at the left gusset. Glue joint failed, not the wood."
  "NOV 19" "Test 3 · full bridge v1" "31 kg" note "Deflected about 6 mm before failure."
  "NOV 12" "Test 2 · single truss" "19 kg"
  "NOV 5" "Test 1 · prototype" "12 kg" note "No gussets yet."
- No chart.

Right column as in A1.
```

## D3 · Writing section: Overgrome's Story (Slice D)

```
Screen: the project page for "Overgrome", "Story" selected in the rail. The center and right columns are replaced by the app's reading surface for a note: a paper-white page, max width 680px, with a serif title "Story" and a monospace pencil-gray line "WRITING · EDITED NOV 28".

Body in serif, 16px, comfortable line height, three paragraphs of placeholder story prose about a fungal forest called the Rotwood and a knight who guards a dry well. One sentence in the second paragraph has a lime wash highlight.

A 280px margin column on the right holds one card in lime wash #EDF8C8, aligned level with the highlighted sentence: a small monospace label "QUESTION", the question "Why does the knight guard the well?", and below it a short answer in the UI sans with a tiny citation chip "Story". At the foot of the margin column, a quiet field "Ask about this passage".
```

---

## Notes for iterating

- If lime spreads everywhere, add: "Lime appears on at most four elements in the whole image."
- If GPT adds progress rings or bars anyway, add: "There are no progress rings, bars or percentages anywhere in the image."
- If the Board turns into a masonry wall, add: "All cards are exactly the same size, aligned to a strict grid, like index cards in a tray."
- If cards look like Notion or Pinterest tiles, add: "Cards are paper folios with a small index tab on the top-left edge and a faint second sheet behind, not rounded web cards with big images."
- If the rail fills with extra icons, add: "The far-left rail has exactly four icons and nothing else."
- If the Tracker looks like a spreadsheet, add: "Rows are separated by faint rules only; there are no vertical gridlines and no cell borders."

## Saving the frames

Save approved frames to `docs/design/mockups/project-workspaces/` with these names, and keep a README table like `docs/design/mockups/reality-loop/README.md` (file, slice, status, notes):

`A1-board.png`, `A2-board-search-menu.png`, `A3-board-add-flyout.png`, `B1-projects-index.png`, `B2-move-file.png`, `B3-move-cards.png`, `C1-tracker-no-rings.png` (approved) and `C1-tracker-rings.png` (rejected, kept for the record), `C2-item-panel.png`, `C3-task-editor-item.png`, `C4-completion-offer.png`, `D1-sequence.png`, `D2-log.png`, `D3-writing.png`.

Frames are references for layout, hierarchy and state. Exact copy stays with the spec's Copy table.
