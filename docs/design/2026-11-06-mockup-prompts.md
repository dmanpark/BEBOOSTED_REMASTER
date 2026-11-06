# BeBoosted Reality Loop: mockup prompts for GPT image generation

How to use: paste the **Style block** first, then one **Screen prompt** below it, as a single message. Generate one screen per request; image models degrade when asked for several. Ask for landscape at 1440×960 (or "3:2 landscape"). If the text comes out garbled, re-run with "render only the text in quotation marks; keep all other labels as short gray placeholder lines." Iterate on one screen until it matches before moving on.

Companion plan: `docs/superpowers/plans/2026-11-06-reality-loop-program.md`. Slice letters below match it.

---

## Style block (paste at the top of every prompt)

```
Create a high-fidelity, flat UI mockup of a Windows desktop productivity app called BeBoosted, as a clean screenshot, 1440×960 landscape, no device frame, no drop shadow around the window, no hands, no photos, no illustrations.

Visual system, follow exactly:
- Background: workbench cream #F2EEDB. Main working surfaces: paper white #FCFCF8.
- Text: graphite #20231F for primary text, pencil gray #73776E for secondary text and metadata.
- Accent: highlighter lime #C8F24A used ONLY for active states, progress, "now" markers, primary buttons, and the current-day chip. Lime wash #EDF8C8 ONLY for AI proposals and quiet generated labels. Never lime text on white.
- Project accents are muted: umber and slate, used as thin 3px edges or small chips, always subordinate to lime.
- Rules and borders: thin 1px graphite at 8–25% opacity. Conflicts and shortfalls are drawn as fine diagonal graphite hatching, never red.
- Typography: a geometric humanist sans (like Instrument Sans) for UI and titles; a monospace (like IBM Plex Mono) for times, durations, counts, ranks, and small uppercase labels; a serif (like Newsreader) only for document titles inside the Files area. Smallest text 11px. Headings are weight 600, not bold black.
- Geometry: modest corner radii 4–10px, no pills, generous whitespace, 4px grid, flat surfaces. Drop shadows appear only on drawers, popovers, and the tactile "folio" file cards.
- Mood: academic workbench, calm, precise, slightly dense but clear. Looks like a serious planning desk, not a startup dashboard.

Hard exclusions: no emojis, no gradients, no bright multicolor charts, no progress rings, no streak counters, no mascots, no rounded bubbly cards, no red alerts, no dark mode.

App shell that appears on most screens: a 52px icon rail on the left (brandmark at top; Calendar, Inbox, Projects icons; Settings at the bottom), a compact top bar with the date and a Today / Week segmented switch, and a collapsed chat composer strip along the bottom with a small lime square and the hint "Ctrl+J".
```

---

## A1 · Today list with coverage rules, calibration note, and a re-slot proposal (Slices A + B)

```
Screen: the Today view. Top bar shows "Thursday, November 6" with the segmented switch set to Today. The main surface is a centered paper-white list, max width 880px, with three sections separated by small uppercase monospace headers: "SCHEDULED", "UNSCHEDULED", "COMPLETED", and a right-aligned counter "2 of 6 complete".

Scheduled rows (each has a round checkbox on the left, a monospace time, a title, a project chip, and quiet action icons on the right):
1. "9:00–10:30"  "Draft §2.1"  chip "Thesis"  rank marker "P1". Under this row a 2px rule: the left 60% solid graphite, the right 40% fine diagonal hatching; beneath the rule, monospace pencil-gray text "3 h of 5 h before Fri".
2. "11:00–11:45"  "Lab app"  chip "Schoolwork"  rank "P2". A full solid graphite 2px rule beneath, no label.
3. A proposal row rendered in lime wash #EDF8C8 with a dashed graphite outline: "2:00–2:40"  "Read 1 paper"  small monospace label "Re-slot · 40 min left", and two small text buttons "Approve" and "Remove".

Unscheduled rows (checkbox, title, metadata): "Morning run — 5 km" with "45 min · Fri"; "Email Ms. Rivera" with "15 min · Mon", rank "P3", and under it a rule that is 20% graphite and 80% hatched with the label "15 min of 1 h 15 before Mon".

Completed section collapsed, showing "2 completed" in pencil gray.

Keep everything flat, aligned on a 4px grid, lots of whitespace. Only the proposal row and the P1 marker use any lime.
```

## A2 · Whole-task editor with the estimate margin note (Slice A)

```
Screen: a modal editor card, 480px wide, centered over a dimmed Today list. The dim is a translucent cream, not black.

Card header: a 7×7px lime square followed by small uppercase monospace "WHOLE TASK". Fields stacked with small uppercase monospace labels: "TITLE" with value "Draft §2.1"; "PROJECT" with a chip "Thesis"; "DEADLINE" with "Fri, Nov 7"; "ESTIMATE" with "1 h 30".

Directly beneath the ESTIMATE field, a second line in 11px monospace pencil gray: "Past sessions of this task: 2 h 10 of 1 h 30 planned". No icon, no box; it reads like a margin annotation.

A section "COMPLETION" with an unchecked checkbox "Mark whole task complete" and a note "Completing or reopening applies to all 3 sessions."

A section "SCHEDULE" listing three compact two-line rows separated by fine rules: "Wed, Nov 5 / 9:00–10:00 AM · Session 1 of 3" (slightly muted, with a small chip "Done"), "Thu, Nov 6 / 9:00–10:30 AM · Session 2 of 3", "Fri, Nov 7 / 1:00–2:00 PM · Session 3 of 3", each with quiet "Edit" and "Remove" text actions. Below: "Add session" and "Unschedule all".

Footer: "Delete task" on the left in graphite, "Cancel" and a lime primary button "Save task" on the right.
```

## A3 · Week view with a plan draft and the reality line (Slice A)

```
Screen: the Week view. Seven day columns Monday to Sunday with a monospace hour gutter from 8 AM to 9 PM on the left and fine horizontal hour rules. Today (Thursday) has a small lime chip "THU 6" in its header; other headers are monospace graphite.

Blocks: several approved sessions in paper white with a 3px slate or umber left edge and a title in sans; several AI proposals in lime wash with dashed graphite outlines and a tiny lime spark chip in their corner; one conflict where a proposal overlaps a block, shown with fine diagonal hatching on both.

A floating panel in the lower right, paper white with a soft shadow, titled "Plan draft · This week": "6 sessions · 7 h" in large monospace; below it a 1px dashed graphite rule, then one line in 11px monospace pencil gray: "Your weeks have realized about 18 h of 26 h planned (last 8 weeks)." Two buttons: lime primary "Approve plan" and quiet "Discard draft".

Nothing else is lime except the today chip, the proposals, and the primary button.
```

## C1 · The Desk overlay (Slice C)

```
Screen: a full-window focused overlay called the Desk, replacing the calendar. The icon rail stays on the left. Background workbench cream.

Top area: a monospace uppercase scope line in pencil gray "DESK · THU, NOV 6 · 9:00–10:30 AM", then a large sans title "Jane Eyre 11–20", beneath it in pencil gray "Read Jane Eyre 1–20 · Schoolwork".

Two paper-white columns with a soft shadow. Left column (about 38% width): a quoted block with a thin graphite left rule and monospace header "FROM TUE, NOV 4", body text "Stopped at ch. 10; Rochester's first appearance — note the fire motif." Then a small uppercase header "MATERIALS" and a shelf of two tactile folio cards (layered cream underlay, a small labeled tab on top edge, serif titles): "Reading notes · 6 resources" and "Essay prep · 3 resources". Above the shelf, one resource row with a lime-wash chip "cited": "Jane Eyre — Ch. 9–12 notes".

Right column (about 62%): a reading surface showing a document titled in serif "Jane Eyre — Ch. 9–12 notes" with two paragraphs of placeholder gray text lines.

Bottom bar across the width: a thin 2px ruled strip representing 9:00 to 10:30 with a lime dot about one third along (now = 9:30); to its right a round checkbox, a small secondary "…" button, and a long single-line text field with placeholder "Where I stopped (optional)". No timer, no countdown numbers.
```

## C2 · Week blocks with the NOTE tab, and the outcome flyout (Slice C)

```
Screen: a zoomed crop of the Week view (three day columns visible, Wednesday to Friday, 8 AM to 1 PM), large enough to see block details.

One paper-white block "Draft §2.1" on Thursday 9:00–10:30 with a slate left edge carries a small index tab on its top edge: a 18px-tall cream tab with rounded top corners and the monospace label "NOTE" in graphite. No other block has a tab.

Over the Friday block "Lab app" an open outcome flyout (paper white, soft shadow, 8px radius): a round checkbox row "Done", a row "Needs more time" with a small monospace field "40" and "min left", a row "Didn't happen", a fine rule, then a single-line text field with placeholder "Where I stopped (optional)", then a quiet text action "Remove from calendar".

Keep it flat and precise; the only lime on screen is the current-time dot on the gutter.
```

## D1 · Composer with live hint chips and a Send button (Slice D)

```
Screen: the Today view (list faintly visible behind) with the bottom composer strip expanded upward into a panel about 60% of the window height, paper white with a soft shadow, centered with margins.

Panel header: a small lime square and the title "BeBoosted" with a pencil-gray note "temporary — collapses on close".

Input field at the bottom of the panel, 44px tall with a thin graphite border, containing the typed text: "Finish my DECA presentation before Friday. It probably needs two focused sessions."

Directly under the field, three small chips in lime wash #EDF8C8 with 4px radius and monospace graphite text, each with a tiny × on its right: "Fri", "2 h", "DECA". At the end of the chip row, pencil-gray monospace "preview".

To the right of the input, a lime primary button "Send ↵".

Above the input, one previous exchange: a right-aligned user bubble in cream "Plan my week", and an assistant message in plain text "Drafted 6 sessions on your calendar." Nothing else.
```

## E1 · Rank provenance flyout on the Inbox drawer (Slice E)

```
Screen: the Week view behind a dim cream scrim, with the Inbox drawer open on the right (420px wide, paper white, soft shadow). Drawer header "Inbox" with a monospace count "7". A capture field at the top with placeholder "Add a task".

Task rows: title in sans, metadata in monospace pencil gray, and a small monospace rank chip at the right such as "#1", "#2", "#2", "#3". Rows: "Draft §2.1 · 1 h 30 · Fri" (#1), "Lab app · 45 min · Thu" (#2), "Read 1 paper · 1 h · Thu" (#2), "Email Ms. Rivera · 15 min · Mon" (#3).

The "#2" chip on "Lab app" is active (lime fill) and has an open flyout beside it (paper white, 8px radius, shadow): heading "Why #2 · This week"; three trail rows in sans with a small monospace relation word in pencil gray: "Above  Email Ms. Rivera", "Below  Draft §2.1", "Tied with  Read 1 paper" where the tied row has a thin lime-wash bracket on its left. A fine rule, then a quiet text button "Re-rank".

Drawer footer: a lime primary button "Plan…" and a quiet button "Priority Sort".
```

## E2 · Project Sort full-screen and the Week allocation bar (Slice E)

```
Two stacked panels in one image, each 1440×480, both flat.

Top panel: a full-screen focused comparison surface on workbench cream with no rail. Centered prompt in large sans: "If only one project moves forward this week, which should it be?" Below it two large paper-white cards side by side, each with a 3px muted accent edge (one umber, one slate), a project name in sans weight 600 ("DECA" and "Thesis"), and monospace metadata ("4 open tasks · 6 h scheduled", "3 open tasks · 2 h scheduled"). Between them a small button "Too tough to decide [T]". Under the cards, pencil-gray monospace status "Project Sort · This week · Comparison 2" and a 3px lime progress strip about 40% filled.

Bottom panel: the Week view header area only. Under the day headers, a 4px horizontal bar split into segments colored umber, slate, and graphite in proportion 6:4:2, with monospace labels beneath each segment in pencil gray: "DECA 6 h", "Thesis 4 h", "No project 2 h". No percentages anywhere.
```

## F1 · Margin questions in a File reading pane (Slice F)

```
Screen: the Projects section showing an open File. Left: a folio tab header reading "FILE · THESIS" in monospace and a serif title "Reading notes". A resource list on the left (about 300px) with kind chips ("Note", "Link", "Google Doc") and one selected row in lime wash: "Ch. 9–12 notes".

Center: the reading pane, paper white, serif title "Ch. 9–12 notes" and several paragraphs of body text in sans. One sentence in the second paragraph is highlighted with a lime-wash background: "the fire motif returns at Thornfield".

Right: a 280px annotation column aligned to the highlighted sentence. One annotation card (paper white, thin graphite border, 6px radius): monospace header "NOV 6", body text "The motif appears three times in these chapters; see the Thornfield passage and the dream in ch. 11.", a citation chip "Ch. 9–12 notes", and two quiet text actions "Open source" and "Remove". Beneath the annotation column, a small input with placeholder "Ask about the selected passage…".

No chat bubbles; the answer lives in the margin.
```

## G1 · The Horizon drawer (Slice G)

```
Screen: the Week view behind a dim cream scrim with a right-side drawer open (440px, paper white, soft shadow) titled "Horizon" and a monospace chip "Wk 45 · 4 deadlines" in the drawer header.

Inside: a vertical ruled timeline of eight weeks. Each week is a row with a monospace label at the left such as "WK 45 · Nov 3–9", "WK 46 · Nov 10–16", through "WK 52 · Dec 22–28", with a fine horizontal rule. The current week's label has a small lime chip. Deadlines sit on the rules as small graphite ticks with the task title in sans to the right and a project chip: "Draft §2.1 · Thesis" on WK 45 with a 2px coverage rule under it (60% graphite, 40% hatched) and monospace "3 h of 5 h"; "DECA regionals deck · DECA" on WK 46; "Lab report 3 · Schoolwork" on WK 47; "Scholarship essay" on WK 50. Empty weeks show only a short pencil-gray "—" at the right of the rule.

One tick is mid-drag toward WK 47, drawn as a dashed graphite ghost at the destination.
```

## H1 · Repeating session editor with Skip / Move this occurrence (Slice H)

```
Screen: a modal editor card, 408px wide, centered over a dimmed Week view. Header: a 7×7px lime square and uppercase monospace "REPEATING SCHEDULE", then the parent task "Morning run — 5 km" in pencil gray.

Section "THIS OCCURRENCE · TUE, NOV 11" with: a checkbox "Mark this occurrence complete" and the note "Only Tue, Nov 11. Other occurrences aren't affected."; a quiet text action "Skip this occurrence"; a checkbox "Move only this occurrence" that is checked, revealing three small fields "DATE Wed, Nov 12", "START 7:00 AM", "END 7:45 AM"; a small monospace chip "moved" beside the section title.

Section "REPEATING SCHEDULE": "START 6:30 AM", "END 7:15 AM", a checked "Repeats" toggle, seven weekday chips with Mon Wed Fri active in graphite outline (not lime), and the sentence "Time and weekday changes apply to every occurrence of this schedule."

Footer: "Remove schedule" on the left, "Edit whole task" link, "Cancel", lime primary "Save schedule".
```

## H2 · Swap or push on drop (Slice H)

```
Screen: a zoomed crop of the Week view showing Thursday and Friday columns, 1 PM to 6 PM. A block "Lab app" (paper white, slate edge) sits Thursday 2:00–3:00. A dragged block "Read 1 paper" is being dropped onto 2:00–3:00 on Thursday, shown as a lime-wash dashed outline over the same slot. Below it, a second dashed ghost outline in graphite (not lime) shows "Lab app" displaced to 3:00–4:00.

A small flyout beside the drop point (paper white, 8px radius, shadow) lists four options in sans: "Swap with Lab app", "Push Lab app later", "Keep the overlap", "Cancel". The first option is hovered with a faint cream wash.
```

## H3 · The session ledger drawer (Slice H)

```
Screen: the Today view behind a dim cream scrim with a right drawer open (400px, paper white, soft shadow) titled "This session". A list of rows, each with a monospace time at the left in pencil gray and a sans description, and a quiet "Undo" text button at the right:
"10:42  Marked “Draft §2.1” done"
"10:31  Moved “Lab app” to 4:00 PM"
"10:20  Approved plan · 6 sessions"
"09:58  Deleted “Read 1 paper” and 2 sessions"
"09:55  Scheduled “Email Ms. Rivera” · Mon 9:00 AM"
Rows separated by fine rules; the newest row at the top. Footer in pencil gray: "Ctrl+H toggles this list."
```

## H4 · Compact Week cards (Slice H)

```
Screen: a zoomed crop of the Week view, Monday to Wednesday, 9 AM to 1 PM, where Tuesday 10:00–11:00 has three overlapping sessions laid out in three narrow columns. Each is a compact card: single line, title only in 12px sans truncated with an ellipsis, a 3px accent edge, no time text. Hovering the middle card shows a small monospace tooltip "10:00–11:00 · Lab app". Elsewhere a normal two-line card for comparison: "Draft §2.1" with "9:00–10:30" in monospace. Flat, precise, lots of fine rules.
```

---

## Notes for iterating

- If GPT renders the lime too saturated or everywhere, add: "Lime appears on at most three elements in the whole image."
- If it adds a sidebar with many icons, add: "The left rail has exactly four icons and nothing else."
- If type looks bold and heavy, add: "All headings are medium weight; body text is regular weight; the overall impression is light and airy."
- For side-by-side before/after shots of a single change, ask for "two identical panels stacked vertically; the only difference is …" and name the difference.
