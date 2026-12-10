# BeBoosted Implementation Report

Maintained incrementally: each phase's record was appended immediately after its
verification gate passed. Phases 1–8, the Reality Loop program (Slices A–H) and the
Project Workspaces program (Slices A–D) are complete.

## Executive summary

- **What is implemented:** the full approved scope across eight phases, plus the Reality
  Loop program (Slices A–H, in its own section) — the Academic Workbench shell with
  bundled OFL fonts and design tokens; a universal Inbox with
  capture, editing, project assignment, and completion; a computed timeline calendar
  (Today + Week) with local fixed/recurring commitments, drag/resize/keyboard movement,
  15/5-minute snapping, conflict hatching, current-time indicator, and outcome recording
  (Done / Needs more time / Didn't happen) with a quiet review notice; adaptive Priority
  Sort with real ties, period-scoped dense ordinal ranks, tiers, undo, and early exit;
  deterministic plan drafts rendered as lime-wash dashed proposals with per-block Why
  evidence, individual/batch approval, a 10-second undo toast, and session Ctrl+Z;
  Projects with tactile folio Files, four resource types in app-controlled storage,
  previews, and local indexing; and a vendor-neutral AI layer with a deterministic local
  provider driving review-first task capture, project-scoped answers with exact
  citations, plan intents, separate task/calendar permissions, and provenance with
  Needs-review invalidation. All state is local SQLite behind twenty-five migrations.
- **Current usability:** a first-time user can capture tasks, rank them, draft and
  approve a realistic day or week, record outcomes, keep project materials in Files, and
  ask project-scoped questions — entirely offline, no account.
- **Windows status:** verified — clean builds with warnings-as-errors, 1,561 +
  2,173 tests passing (25 opt-in captures skipped), dev and packaged (self-contained
  win-x64) launches on clean profiles applying migrations 1–20.
- **macOS status:** code-ready, not runtime-verified. The solution publishes for
  osx-arm64 from Windows; platform behavior sits behind `IAppDataPaths`,
  `IKeymapService`, and `IFileRevealService`. See "macOS readiness".
- **Important limitations:** no external calendar providers or network AI (by scope —
  interfaces are in place); document indexing is title/filename-level; recurring
  commitments edit as a series; chat history is session-only.

## Source authority

- **Claude Design project:** `fd7f9935-dc5e-4a27-9ca9-72361a41bccf` — file
  `BeBoosted Remaster.dc.html` (frames 01–10: Today, Week+Inbox, Priority Sort, Plan
  draft, Project, Project File, AI task review, AI permissions, component sheet,
  flow/design notes). `support.js` confirmed as design-doc runtime only; nothing from it
  is used in production.
- **Local specifications:** `docs/superpowers/specs/2026-08-11-beboosted-remaster-design.md`
  (approved spec), `docs/design/reference-designs.md`, `docs/design/claude-ui-mockup-prompt.md`.
- **Source priority:** implementation prompt > approved spec > Claude Design mockups >
  reference designs. No material contradictions found; ambiguities were resolved by the
  approved Phase 0 defaults (fixed local commitments in v1, Inbox as drawer, estimated
  Priority Sort progress, 15/5-minute snapping, 10s undo, user-resolved conflicts,
  custom ranges reuse the week engine).
- **Documented mockup deviations:** 11px minimum type size (mockups use 8–10px);
  Ctrl-based shortcuts on Windows (mockups show ⌘); bundled fonts instead of Google
  Fonts; no hard-coded mockup coordinates — layout is computed.

## Architecture

### Solution tree

```
BeBoosted.slnx
├─ src/BeBoosted.Domain            pure domain (no dependencies)
├─ src/BeBoosted.Application       use cases + ports (IAppDataPaths, ISettingsStore, IClock, …)
├─ src/BeBoosted.Infrastructure    SQLite (connection factory, migration runner, embedded
│                                  migrations, settings store), DefaultAppDataPaths, SystemClock
├─ src/BeBoosted.Desktop           Avalonia 12 UI: views, ViewModels, styles/tokens, platform
│                                  services (keymap, window state), composition root
├─ tests/BeBoosted.Tests           domain/application/infrastructure tests (file-based SQLite)
└─ tests/BeBoosted.Desktop.Tests   ViewModel tests + Avalonia headless UI/screenshot tests
```

### Dependency graph

`Desktop → Application → Domain`; `Infrastructure → Application → Domain`;
Desktop references Infrastructure **only** in the composition root (`App.axaml.cs`).
Domain depends on nothing.

### Important interfaces

| Interface | Layer | Purpose |
|---|---|---|
| `IAppDataPaths` | Application | Platform data/logs/resources locations; `BEBOOSTED_DATA_DIR` override for clean-profile testing |
| `ISettingsStore` | Application | Synchronous local key/value settings (SQLite-backed) |
| `IClock` | Application | Deterministic time source for tests |
| `IKeymapService` | Desktop.Platform | Ctrl vs ⌘ gestures and display strings |

### Persistence architecture

Single SQLite file `beboosted.db` (WAL, foreign keys on) under the app-data root.
Forward-only SQL migrations embedded as `Persistence/Migrations/NNNN_name.sql`, applied
in version order by `MigrationRunner`, each in its own transaction, recorded in
`schema_migrations`. Migration failure at startup shows a dedicated error window instead
of crashing.

### Important interfaces (final)

The table above lists Phase-1 interfaces; the full port surface grew to include
`ITaskRepository`, `ICalendarBlockRepository`, `IPrioritizationRepository`,
`IPlanningProposalRepository`, `IProjectRepository` / `IProjectFileRepository` /
`IResourceRepository`, `IResourceStorage`, `IResourceIndexer`, `IAiProvider`,
`IAiProvenanceRepository`, `IProvenanceInvalidator`, and the Desktop platform ports
`IKeymapService` and `IFileRevealService`.

### Calendar-layout architecture

Pure, Avalonia-free engine in `Desktop/CalendarEngine`: `TimelineGeometry` maps time↔Y
for a configurable visible range (6:00–23:00 at 56px/hour) with snapping and clamping;
`OverlapLayout` clusters transitively-overlapping intervals and greedily reuses freed
columns. `TimelinePanel` (custom panel) arranges block views from attached
start/duration minutes — live re-arrange powers drag/resize feedback — while
`TimelineDecorations` renders hour rules, the current-time indicator, and the dashed
lime drop preview. One `TimelineSurfaceView` serves Today (one lane) and Week (seven).
Conflicts come from the domain `ConflictDetector` over blocks *and* pending proposals;
they are only ever surfaced, never auto-resolved.

### AI/provider architecture

`IAiProvider` (Application) exposes typed operations: task extraction, metadata
suggestion, and project-scoped Q&A; planning reuses the deterministic domain scheduler.
Version one registers `LocalHeuristicAiProvider` — fully deterministic and offline — so
every workflow is testable without an API key; a network provider slots in behind the
same port. `AiService` enforces the two separate permissions (task capture, calendar
planning; both review-first by default), stamps every derived item with `AiProvenance`
(operation + exact source resource ids), persists project answers with citations, and
flags provenance Needs-review when a source changes or disappears (hooked into resource
delete/edit). Retrieval is project-scoped by construction: the provider's only search
surface is `IResourceRepository.SearchInProject`.

## Design system implementation

- **Colors:** six spec tokens plus formalized extended tokens (fixed-event cream gray
  `#ECE9DC`, folio underlay `#F6F3E4`, ink-hover `#5A6B1E`, project accents umber/slate,
  graphite alpha ramp 8–55%, lime halo) in `Styles/Tokens.axaml`.
- **Typography:** Instrument Sans (UI), IBM Plex Mono (times/metadata), Newsreader 14pt
  optical (File titles) — bundled as static TTFs with their OFL 1.1 licenses in
  `Assets/Fonts/**`. A headless test asserts every design weight (400/500/600/700)
  resolves to a real glyph typeface, guarding the GDI per-weight family-name pitfall.
- **Type ramp:** 11px floor for metadata (mockups used 8–10px), body 13, headings 15/22,
  prompt 27.
- **Geometry/spacing:** 4px grid tokens, radii 4–10 (no pills), rules at graphite alpha
  levels, shadows reserved for drawers/popovers/Files.
- **Focus:** graphite border + lime halo on `:focus-visible` in all custom templates.
- **Accessibility deviations from mockups:** larger minimum text; automation names on
  icon-only controls; real RadioButton semantics for rail and segmented switch.

---

## Phase 1 — Foundation

### Intended scope
Solution structure, build/test infrastructure, design tokens and bundled fonts,
application shell with navigation, settings persistence, local database and migrations.

### Work completed
- Solution (`BeBoosted.slnx`), six projects, `Directory.Build.props`
  (net10.0, nullable, warnings-as-errors, compiled bindings by default),
  `Directory.Packages.props` (central pinning), `global.json` (SDK 10.0.100 latestFeature),
  `.editorconfig`, `.gitignore`.
- Design tokens, typography, icon geometry, and control styles (custom templates for
  Button, rail toggles, segmented switch) — `src/BeBoosted.Desktop/Styles/*.axaml`.
- Bundled fonts: Instrument Sans (Regular/Medium/SemiBold/Bold, upstream repo statics),
  IBM Plex Mono (Regular/Medium/SemiBold, google/fonts statics), Newsreader 14pt
  (Regular/Medium/SemiBold, Google Fonts static instances) + OFL.txt per family.
- Application shell: 52px icon rail (brandmark, Calendar/Inbox/Projects, Settings at
  bottom), per-section top bars, date navigation with Monday-start week ranges,
  Today/Week segmented switch, collapsed composer visual, floating Inbox drawer shell
  with empty state, Escape-to-close.
- Persistence: `SqliteConnectionFactory` (WAL/FK), `MigrationRunner` +
  `EmbeddedMigrations`, migration `0001_initial` (settings table, STRICT),
  `SqliteSettingsStore`, `AppSettings` facade, last-used-view persistence,
  `WindowStateService` (size/position/maximized with off-screen guard).
- Composition: Serilog (rolling file in app-data logs + debug sink), M.E.DI container,
  startup migration with error window fallback, clean shutdown flushing.

### Architecture and behavior decisions
- `ISettingsStore` is synchronous by design (local SQLite; needed before the UI loop).
- The Inbox rail control is a ToggleButton (drawer), not a RadioButton section.
- The composer is an inert visual until Phase 7 (no shortcut chip shown yet, so no
  keyboard affordance is advertised that does nothing).
- `BeBoosted.Domain` is intentionally empty in Phase 1; first domain types land with
  Phase 2 to avoid speculative modeling.
- Avalonia 12 note: DevTools moved to `AvaloniaUI.DiagnosticsSupport` (Debug-only).

### Tests added (48 total; 21 + 27)
Migration order/idempotence/duplicate detection/rollback-on-failure, embedded migration
loading, settings round-trip incl. file reopen, WindowPlacement parsing, AppSettings
defaults/corrupt values, ShellViewModel navigation + drawer, CalendarViewModel
persistence/navigation/week-range/headers (en-US pinned), font weight resolution
(10 cases), shell smoke (rail/composer/section swap/drawer), screenshot capture
(skipped unless `BEBOOSTED_SCREENSHOT_DIR` is set).

### Verification
```
dotnet format BeBoosted.slnx --verify-no-changes   # clean
dotnet build BeBoosted.slnx -warnaserror           # 0 warnings, 0 errors
dotnet test BeBoosted.slnx                         # 21 passed; 27 passed (1 skipped-by-design)
# real launch, clean profile:
BEBOOSTED_DATA_DIR=<temp> BeBoosted.exe            # alive after 6s; db + WAL + logs created;
                                                   # "Applied migration 1 initial" logged
```

### Screenshots
`docs/implementation/screenshots/phase1/` — shell (Today, Week, Inbox drawer, Settings)
at 1440×960 and 1280×800. Compared against Frame 01/02 chrome: rail, top bar, segmented
switch, composer, and drawer match the design language; calendar canvas is an explicit
empty state until Phase 3.

### Problems discovered during self-review
- `Application` namespace collision with `Avalonia.Application` → qualified base class.
- `Bitmap.Save(string)` obsolete in Avalonia 12 → `PngBitmapEncoderOptions` overload.
- Static font instances carry GDI per-weight family names (id1); Skia resolves via
  typographic family (id16) — verified by dedicated tests rather than assumed.

### Known remaining limitations
- Calendar/Projects surfaces are explicit empty states pending Phases 3/6.
- A runtime settings-write failure (e.g. disk full) would surface as an unhandled
  exception; acceptable for now, revisit with a global exception handler (tracked).
- Window position restore uses logical size + pixel position; per-monitor DPI mixes are
  approximated (screen-intersection guard prevents off-screen windows).

### Local commit
`a7af431` — phase 1: establish Avalonia foundation

---

## Phase 2 — Tasks and Inbox

### Intended scope
Task domain behavior, repository, universal Inbox, capture and editing, completion outcomes.

### Work completed
- **Domain** (`BeBoosted.Domain`): strongly-typed IDs for every core entity (`TaskId`,
  `ProjectId`, `CalendarBlockId`, `PlanningProposalId`, `ComparisonId`, `AiProvenanceId`, …),
  `DomainException`, `TaskItem` entity (validated title, positive duration, deadline,
  project link, constraints, recurrence, origin, provenance slot, completion state,
  created/modified stamps; `Complete`/`Reopen` idempotent; `RecordNeedsMoreTime` replaces
  the estimate and keeps the task open), `SchedulingConstraints` value object,
  `RecurrenceRule` (daily/weekly with interval + weekday set, `OccursOn` expansion —
  deliberately *not* a habit system).
- **Application**: `ITaskRepository` port (synchronous local persistence by design),
  `TaskService` use cases (capture, update details, complete/reopen, needs-more-time,
  delete) with clock injection.
- **Infrastructure**: migration `0002_tasks` (STRICT table + open-tasks index),
  `SqliteTaskRepository` (full field mapping, invariant-culture ISO storage),
  `RecurrenceSerializer` ("D:n" / "W:n:MO,FR").
- **Desktop**: Inbox drawer becomes real — fast capture (plus Enter), task rows with
  completion circle, title, mono metadata ("Fri · 1 h 30 min", relative deadline names),
  edit flyout (title/deadline/duration/delete), empty state, open-count badge on the rail
  icon and drawer header, capture box auto-focus on open. Fluent accent recolored to
  graphite; text selection lime.

### Architecture and behavior decisions
- Task scheduling state is derived from calendar blocks (Phase 3), never stored on the task.
- Completed tasks leave the Inbox (it is a queue of unscheduled work, not an archive).
- Batch selection + "Plan…" footer intentionally deferred to Phase 4 (Priority Sort) so no
  dead controls ship; mock frame 02's selected-row styling will be reused then.
- Deadlines are date-level (`DateOnly`) per the design frames; durations stored as minutes.

### Tests added (31 new; totals 43 + 36)
TaskItem (validation, idempotent completion, needs-more-time boundaries), RecurrenceRule
(daily/weekly/biweekly occurrence math, invalid rules), SchedulingConstraints,
RecurrenceSerializer round-trips, SqliteTaskRepository (full-field round-trip, update,
missing-row update failure, inbox ordering/exclusion, delete), InboxViewModel (load,
capture/clear, blank input, complete/delete persistence, edit commit incl. blank-title
revert, relative metadata), headless drawer rows + live capture.

### Verification
```
dotnet format --verify-no-changes   # clean
dotnet build -warnaserror           # 0 warnings
dotnet test                         # 43 + 35 passed (1 screenshot skip by design)
# launch smoke on clean profile     # alive, db migrated to version 2
```

### Screenshots
`docs/implementation/screenshots/phase2/` — Inbox drawer populated with the frame-02 task
set at 1440×960 and 1280×800; capture field focus is graphite (accent override verified).

### Problems discovered during self-review
- Avalonia 12 renamed `Watermark` → `PlaceholderText` (build error surfaced it).
- `AvaloniaPropertyChangedEventArgs.GetNewValue<T>` no longer generic — used `NewValue is true`.
- Fluent's blue accent leaked into TextBox focus — repainted `SystemAccentColor*` to
  graphite tones and set lime selection brushes.

### Known remaining limitations
- Edit affordance (pencil) is always visible rather than hover-revealed; acceptable, may
  tighten with the calendar-phase polish pass.
- Capture accepts a bare title only; structured quick-parse belongs to the AI phase.

### Local commit
`9c37281` — phase 2: implement task inbox

---

## Phase 3 — Calendar

### Intended scope
Timeline layout engine, Today and Week views, local calendar blocks (including fixed and
recurring commitments), drag, resize, conflicts, and keyboard movement.

### Work completed
- **Domain:** `CalendarBlock` (fixed commitments with own titles + optional weekly/daily
  recurrence; task blocks; wall-clock date+times that never cross midnight; reserved
  provider/external-id/sync-state fields; outcome recording restricted to task blocks;
  external events refuse edits), `BlockOccurrence`, `ConflictDetector` (same-date overlap
  scan; touching blocks don't conflict).
- **Application:** `ICalendarBlockRepository`, `CalendarService` (fixed commitments,
  `ScheduleTask` with estimate-or-30-min default, move/resize with midnight clamping,
  `RecordOutcome` — Done completes the task, Needs-more-time re-estimates and returns it
  to the Inbox, Didn't-happen leaves it open; recurrence expansion in `GetOccurrences`;
  elapsed-without-outcome query), `InboxQueryService` (Inbox = open tasks with no pending
  block — elapsed-unresolved blocks route through the review notice, never auto-complete).
- **Infrastructure:** migration `0003_calendar_blocks` (STRICT, task FK with cascade,
  date/task indexes), `SqliteCalendarBlockRepository` with candidate-range, elapsed, and
  pending-task queries.
- **Layout engine (pure, no Avalonia):** `TimelineGeometry` (time↔Y, snap+clamp,
  hour marks) and `OverlapLayout` (cluster detection, greedy column reuse).
- **Desktop:** `TimelinePanel` (custom panel arranging blocks by attached time props with
  live re-arrange during drags), `TimelineDecorations` (hour rules, current-time
  indicator with lime dot, dashed lime drop-preview slot with mono time label),
  `TimeGutter`, `HatchOverlay` (conflict hatching), `TimelineSurfaceView` (shared
  Today/Week surface: initial scroll, drop-from-Inbox with snapped preview, focus
  restoration), `CalendarBlockView` (state-classed visuals: cream/locked fixed, paper
  task block with accent edge, done strikethrough, conflict hatch + emphasis; pointer
  drag with 15-min snap / Alt = 5-min; bottom-grip resize; keyboard: ↑/↓ move,
  Shift+↑/↓ resize, ←/→ change day, Enter/Space outcome menu, Delete unschedule),
  outcome flyout (Done / Needs more time with remaining minutes / Didn't happen /
  Remove), review-notice bar with per-block resolution, "New commitment" editor
  (date, start/end, weekly weekday toggles, validation errors), capacity summary in the
  top bar, non-destructive 60-second current-time refresh, Inbox rows as drag sources.

### Architecture and behavior decisions
- Proposals (Phase 5) will render from PlanningProposal state, not calendar_blocks —
  the calendar store holds only approved/fixed items, matching the spec.
- Recurring fixed commitments edit as a series and are locked on the surface; task
  blocks never recur (recurring *tasks* spawn instances later, not habit UI).
- Visible range 6:00–23:00 at a constant 56px hour height with scrolling at both target
  resolutions (the mockup's 48px compact rows were unnecessary once scrolling exists).
- Time metadata renders "1 h 30 min" instead of the mockup's "90 min" for consistency
  with Inbox durations.
- Avalonia 12 changes handled: sealed `Panel.Render` (decorations split into a sibling
  control), `DataObject`→`DataTransfer` drag API, `DoDragDropAsync` requiring the press
  args, class-handler replacement for `AffectsParentArrange`.

### Tests added (53 new; totals 67 + 65)
CalendarBlock rules (validation, outcomes, external lock, recurrence expansion, rename),
ConflictDetector (overlap/touch/cross-day/chains), CalendarService (schedule defaults,
move/resize persistence, all three outcomes incl. Inbox round-trip, weekly recurrence
expansion, elapsed-needing-outcome boundary), SqliteCalendarBlockRepository (full-field
round-trip, outcome update, candidate ranges, elapsed boundary at end==now, pending task
ids, task-delete cascade), TimelineGeometry (linear mapping, snap/clamp, marks),
OverlapLayout (disjoint/touching/pair/chain-reuse/triple/cluster-independence),
CalendarViewModel (day counts, block placement incl. recurrence, conflicts, DataChanged,
review notice lifecycle, capacity summary, commitment editor validation+creation,
keyboard move/resize/day ops, non-destructive RefreshNow), headless seeded-calendar
render (5 Today blocks, 12 Week occurrences, fixed-block lock).

### Verification
```
dotnet format --verify-no-changes   # clean (after one auto-format pass)
dotnet build -warnaserror           # 0 warnings
dotnet test                         # 67 + 64 passed (1 screenshot skip by design)
# clean-profile launch              # alive; migrations 1–3 applied
```

### Screenshots
`docs/implementation/screenshots/phase3/` — Today and Week with the frame-01/02 content
at 1440×960 and 1280×800. Matches the design's calendar state language: cream locked
commitments with lock glyphs, paper task blocks with slate accent edge and completion
circles, lime current-time dot, lime TUE 11 chip, mono gutter.

### Problems discovered during self-review
- `Panel.Render` is sealed in Avalonia 12 → introduced `TimelineDecorations`.
- Avalonia 12's new DataTransfer drag API (typed `DataFormat<string>`, `DoDragDropAsync`).
- Timer-driven reload would have closed open flyouts — `RefreshNow` now mutates
  `NowMinutes` in place.

### Known remaining limitations
- Pointer drags commit on release with live snapping; cross-day drag shows a snapped
  column ghost rather than full free-floating preview.
- Recurring commitments have no per-occurrence exceptions (series-level edits only).
- The mockup's wide right margin on the Today lane is not reproduced; blocks span the
  lane (consistent with Week).

### Local commit
`a20e7ed` — phase 3: implement calendar engine

---

## Phase 4 — Priority Sort

### Intended scope
Adaptive pairwise comparisons, real ties, Today/Week-scoped ordinal ranks, planning
tiers, and the complete accessible comparison UI.

### Work completed
- **Domain:** `PlanningPeriod` (Today anchored to a date / Week anchored to Monday, with
  stable persistence keys), `ComparisonDecision` + `ComparisonResult` (Tie is a first-class
  answer), `PriorityRank` + `PlanningTier`, and `ComparisonSession` — the adaptive
  algorithm. Tasks are placed one at a time by binary insertion among already-ordered
  tie-groups, so each question is maximally informative (~n·log n total). The session is a
  pure function of (candidates, answer log): undo pops the log and replays, which makes
  undo trivially correct and the whole flow deterministic. `BuildRanking()` works at any
  time (Build my plan now): dense ordinal ranks (1, 2, 2, 3), unplaced tasks share the
  trailing ordinal, tiers split into thirds without ever splitting a tied group. Progress
  is an explicit estimate of remaining informative questions — no fabricated scores.
- **Application:** `IPrioritizationRepository`, `PrioritySortService` (session start,
  completion persisting decisions + replacing the period's ranks, rank lookups).
- **Infrastructure:** migration `0004_prioritization` (comparisons history + per-period
  ranks), `SqlitePrioritizationRepository` with transactional rank replacement.
- **Desktop:** full-screen `PrioritySortView` overlay (no rail — the mockup's focused
  frame): centered period prompt, two large card buttons with lime-wash Due chips and
  mono metadata, "Too tough to decide [T]", "Build my plan now", Back (undo), status
  label ("Priority Sort · This week · Comparison 3"), 3px lime estimated-completeness
  strip, keyboard hints, and full keyboard support (←/→/T/Backspace/Esc). Results stage
  shows Protect now / Advance next / Can wait groups with lime ordinal chips and a
  "period only" note. Shell integration: drawer footer "Priority Sort" (enabled at ≥2
  tasks), period follows the visible calendar view, Escape closes sort before drawer,
  rank chips appear on Inbox rows and refresh with the view.

### Architecture and behavior decisions
- Adaptive selection = binary insertion between uncertain neighbors; this satisfies the
  informativeness requirement with a deterministic, fully testable core (no randomness).
- Decisions and ranks persist when a session finishes (including early exit); an
  abandoned session (Esc) writes nothing.
- The progress strip is labeled an estimate; the only numeric claim shown is the
  comparison count.
- Fluent state styles leak into replaced templates through the `PART_ContentPresenter`
  name — presenter renamed to `PART_ButtonContent` (fixed a gray disabled artifact).

### Tests added (25 new; totals 82 + 75)
ComparisonSession (single question for two tasks, tie sharing + dense ranks, immediate
tie continuation, undo restoring the exact question + pure-replay equivalence, undo at
zero, best-effort early ranking, tier thirds incl. all-tied, progress bounds + completion,
n·log n comparison budget, deterministic question sequences, single/empty candidate
edges, period key scoping), SqlitePrioritizationRepository (per-period decisions,
atomic rank replacement, period independence), PrioritySortViewModel (cards with
relative deadlines, tie advance, completion persistence + result groups, early exit,
undo, close-without-save), Shell integration (two-task gate, period from view, rank
chips after sort, Escape layering).

### Verification
```
dotnet format --verify-no-changes   # clean
dotnet build -warnaserror           # 0 warnings
dotnet test                         # 82 + 74 passed (1 screenshot skip by design)
# clean-profile launch              # migration 4 applied
```

### Screenshots
`docs/implementation/screenshots/phase4/` — comparison stage and results stage at both
resolutions, plus refreshed shell screens. Matches frame 03's composition: focused cream
surface, two paper cards, lime Due chips, tie button with T chip, progress strip.

### Problems discovered during self-review
- Two hand-derived test scripts didn't match the algorithm's actual pivot sequence —
  corrected the scripts (the algorithm was right).
- Disabled Back button rendered with Fluent's gray fill (template name leak) — fixed.

### Known remaining limitations
- Inbox batch *selection* for sorting a subset arrives with Phase 5's Plan flow; sorting
  currently ranks the whole Inbox queue.
- Tier chips on the results screen share one lime-wash treatment (component sheet shows
  three intensities) — polish candidate.

### Local commit
`79d2487` — phase 4: implement Priority Sort

---

## Phase 5 — Plan drafts

### Intended scope
Scheduling service, proposal blocks, Why evidence, individual and batch approval,
undo, and replanning.

### Work completed
- **Domain:** `PlanningProposal` + `ProposedBlock` (pending/approved/removed statuses;
  a proposed block's id becomes the calendar block's id on approval, making approval
  traceable and undoable; drafts never mutate the approved calendar), `WhyEvidence`
  (deadline/duration/priority/availability/source — user-relevant facts, never
  chain-of-thought), and `DeterministicScheduler`: rank-then-deadline-then-capture
  ordering, first-fit into the 8:00–21:00 planning window, 15-minute snapping, never
  before "now" on today, task time-of-day/not-before constraints, sessions capped at
  90 minutes with tiny remainders folded in, partial-session rollback when a task can't
  fully fit, per-task unplaced reasons, and Why evidence generation (including
  "Rank #1 · above …" from Priority Sort results).
- **Application:** `IPlanningProposalRepository`, `PlanningService` (single active draft;
  creating a new draft discards the old; move/resize/remove pending blocks; per-block and
  batch approval materializing calendar blocks; `UndoApproval` deleting the created
  blocks and reverting the draft; discard).
- **Infrastructure:** migration `0005_planning` (proposals + blocks with evidence
  columns, cascade delete), `SqlitePlanningProposalRepository` (transactional full-state
  save, active-draft query).
- **Desktop:** proposals render as lime-wash blocks with dashed graphite outlines and a
  lime spark chip; drag/resize/keyboard movement reuse the existing interactions but
  route through the planning service; the spark chip opens a flyout with **Approve this
  block**, **Remove**, and the Why evidence trail (DEADLINE / DURATION / PRIORITY /
  OPEN TIME / SOURCE); floating **Plan draft** summary panel (counts, leftover note,
  Approve plan, Discard draft); 10-second graphite undo toast with a lime Undo button,
  plus session-level Ctrl+Z/⌘Z bound at the window; Inbox drawer footer gains the
  primary **Plan…** action; conflicts include proposals (hatched on both sides) and
  fixed events are never moved by planning.

### Architecture and behavior decisions
- One active draft at a time, matching "plan Today / plan this week" as a single flow.
- Conflict detection was generalized (`TimedItem`) so proposals participate without
  faking domain calendar blocks.
- The unplaced-reason note is transient (recreated with each draft); persisted state
  keeps only the draft itself.
- CalendarBlockViewModel now wraps either an approved block or a proposal behind one
  interface — the timeline surface and keyboard handling did not change.

### Tests added (31 new; totals 104 + 83)
DeterministicScheduler (session splitting incl. remainder folding, never-before-now with
snap, busy-slot first fit, rank ordering + evidence text, session labels without overlap,
deadline-driven unplaced reasons, time-of-day constraints, day overflow, determinism,
no proposal overlap), PlanningService on real SQLite (draft persistence with evidence
round-trip, draft replacement, move/resize/remove persistence, approval materialization
with shared ids and state transitions, batch approval emptying the Inbox queue, undo
restoring blocks/draft/Inbox, discard, unplaced reporting), plan-draft ViewModel flows
(draft creation on the calendar, batch approval with undo toast, Ctrl+Z restore,
individual approve/remove, keyboard nudge of proposals, proposal-over-fixed conflict
with the fixed event untouched, discard, rank-influenced ordering).

### Verification
```
dotnet format --verify-no-changes   # clean
dotnet build -warnaserror           # 0 warnings
dotnet test                         # 104 + 82 passed (1 screenshot skip by design)
# clean-profile launch              # migration 5 applied
# BeBoosted.Tests re-run 5× — stable after the TempDatabase fix below
```

### Screenshots
`docs/implementation/screenshots/phase5/` — plan draft over Today (lime dashed proposals
+ summary panel), approved plan with the undo toast, at 1440×960 and 1280×800.

### Problems discovered during self-review
- A parallel-test flake: `TempDatabase.Dispose` used the global
  `SqliteConnection.ClearAllPools()` (interfering across concurrently-running classes)
  and let `File.Delete` throw on a lagging WAL handle. Cleanup is now pool-scoped and
  best-effort; verified stable across five consecutive full runs.
- A test initially referenced a fixed "Lunch" block its own setup never seeded.

### Known remaining limitations
- Blocks shorter than ~20 minutes render at an 18px minimum height and can visually
  brush the next block without a real time overlap (cosmetic).
- The mockup's "Review on calendar" summary button is intentionally omitted — the
  calendar is already the review surface.

### Local commit
`bf2c919` — phase 5: implement plan drafts

---

## Phase 6 — Projects and Files

### Intended scope
Minimal Project view, File objects, resources, preview and provenance, local indexing
interfaces.

### Work completed
- **Domain:** `Project` (validated name, restrained accent from `ProjectPalette` —
  six muted colors assigned round-robin, always subordinate to lime), `ProjectFile`
  (title/optional description, flat by construction — no nesting exists in the model),
  `Resource` (document/link/note/image; stable ids; notes carry content, links a URL,
  documents/images an original file name + id-based stored path; `Pending/Indexed/Failed`
  index states; editing a note resets it to Pending for re-indexing).
- **Application:** `IProjectRepository` / `IProjectFileRepository` /
  `IResourceRepository` (including `SetIndexText` and project-scoped `SearchInProject` —
  the retrieval surface Phase 7's AI will be confined to), `IResourceStorage`
  (app-controlled byte store keyed by resource id), `IResourceIndexer` port,
  `ProjectService` (projects/Files/resources CRUD with byte cleanup, cascade delete that
  unlinks tasks, open/recently-completed task queries, upcoming pending blocks per
  project). `TaskService.UpdateDetails` now assigns projects.
- **Infrastructure:** migration `0006_projects` (cascading FKs, index-text column),
  the three SQLite repositories, `LocalResourceStorage`
  (`resources/<id>.<ext>`), `SimpleLocalIndexer` (notes index content, links URL,
  documents/images title+filename with byte verification; missing bytes → Failed).
- **Desktop:** Projects index (accent-chip cards, New project flyout); frame-05 project
  view (accent bar + name, OPEN TASKS with completion circles and mono metadata,
  struck-through recently-completed rows, UPCOMING BLOCKS with accent ticks, the tactile
  folio shelf — layered underlay, labeled tab, Newsreader titles, resource counts —
  New File flyout, disabled "Ask BeBoosted about this project" until Phase 7); frame-06
  File view (folio tab header, serif title, kind-chip resource list with source/date/
  index-state metadata, lime-wash selection, preview pane: serif note reading surface,
  link open-in-browser, image preview with open/reveal, document card with open/reveal,
  provenance section with an honest empty state, per-resource delete, Document/Link/
  Note/Image add actions with platform file pickers); Inbox rows now show project names
  and the edit flyout assigns projects; `IFileRevealService` platform port
  (Explorer/Finder conventions).

### Architecture and behavior decisions
- Brushes are created lazily in ViewModels (composition resources are UI-thread-bound;
  eager creation in plain unit tests poisoned the shared headless session — see below).
- Detail/File surfaces render through `ContentControl` DataTemplates so compiled
  bindings scope correctly across the DataContext switch.
- Document indexing is honest about v1 scope: title + file-name text only (no PDF text
  extraction); recorded as a known limitation.

### Tests added (16 new; totals 112 + 88)
ProjectService on real SQLite (palette rotation, File/resource round-trips incl. index
state, byte import to stable paths + delete cleanup, project-scoped search isolation,
cascade delete unlinking tasks, open/recent task split, upcoming-block filtering,
missing-bytes → Failed re-index), Projects ViewModel flows (create-project navigation,
File creation + breadcrumbs, resource add/select/count/delete with kind chips, project
task completion moving rows, Inbox project names + assignment via the edit flyout).

### Verification
```
dotnet format --verify-no-changes   # clean
dotnet build -warnaserror           # 0 warnings
dotnet test                         # 112 + 87 passed (1 screenshot skip by design)
# Desktop tests re-run 3× — stable after the brush-thread fix
# clean-profile launch              # migrations 1–6 applied
```

### Screenshots
`docs/implementation/screenshots/phase6/` — projects list, frame-05 project view
(College Admissions with two folio Files), frame-06 open File (Metric Proof with note
reading pane, Indexed chip, provenance section) at 1440×960 and 1280×800, produced by
driving the real creation flows.

### Problems discovered during self-review
- Creating `SolidColorBrush` eagerly in ViewModels made plain unit tests construct
  composition resources off the Avalonia session thread, intermittently failing an
  unrelated headless test's cleanup. All accent brushes are now lazy properties.
- Freshly-captured Inbox rows missed the project-choice list (only `Reload` passed it).

### Known remaining limitations
- Document indexing covers title/filename only (no byte-level text extraction in v1).
- Provenance shows an empty state until Phase 7 populates citations.
- Project rename/delete have service + tests but no UI affordance yet (management UI is
  a polish candidate; creation, the primary flow, is complete).

### Local commit
`e7bc35d` — phase 6: implement projects and files

---

## Phase 7 — AI

### Intended scope
Deterministic mock provider, review list, project-scoped retrieval, provider interface
for later real AI connections.

### Work completed
- **Domain:** `AiProvenance` (operation kind, exact source-resource ids, Needs-review
  state) and `AiAnswer` (persisted project answers keyed to their provenance).
- **Application:** `IAiProvider` port with the four typed operations (extract tasks,
  suggest metadata, produce planning input — planning itself reuses the deterministic
  scheduler — and project-scoped Q&A returning exact citations); `IAiProvenanceRepository`;
  `AiPermissionSettings` (task capture and calendar planning as *separate* persisted
  permissions, both defaulting to review-first); `AiService` (review-first extraction,
  `AcceptDrafts` creating AI-origin tasks with shared provenance, auto-add honoring the
  permission while always labeling and keeping provenance, `AskProjectAsync` persisting
  answers + citations, `InvalidateForResource` implementing `IProvenanceInvalidator`,
  `TaskNeedsReview`, and `GetDerivations` for the File provenance panel).
  `ProjectService` now invalidates provenance on resource delete and note edits.
- **Infrastructure:** migration `0007_ai` (provenance + source junction + answers),
  `SqliteAiProvenanceRepository`, and `LocalHeuristicAiProvider` — the deterministic
  local provider: honorific-aware sentence splitting, duration parsing ("45 min",
  "2 hours", "two focused sessions"), relative-deadline parsing (today/tomorrow/weekday),
  keyword-verb duration heuristics, project-name matching, and keyword retrieval strictly
  over the active project's index with a template answer citing at most three resources.
- **Desktop:** the composer is now real — collapsed strip with the platform shortcut
  chip (Ctrl+J/⌘J focuses it), Enter submits, and the frame-07 expanded panel overlays
  the current surface: user bubbles, assistant messages, the reviewable task list
  (lime-wash rows, "AI suggested" chips, in-place title editing, per-row dismiss,
  Add all N / Dismiss all, the settings note), citation chips that navigate to the exact
  resource in its File, plan requests ("plan my week") that draft on the calendar —
  or apply automatically under that separate permission, still labeled and Ctrl+Z-undoable.
  "Ask BeBoosted about this project" is live and scopes the composer; frame-08 Settings
  ships real radio groups for both permissions plus the disabled External events card;
  Inbox rows show **AI added** and **Needs review** chips; the File provenance panel lists
  "Used by …" / "Cited in …" with Needs-review flags.

### Architecture and behavior decisions
- Retrieval cannot leave the active project by construction: the provider's only search
  surface is `IResourceRepository.SearchInProject`.
- Answers persist so citations survive restarts and invalidation is retroactive.
- The deterministic extractor is intentionally naive (it can propose a noise row like
  "It probably needs two focused sessions") — the review-first workflow exists exactly
  to dismiss such rows, and the provider interface lets a real model replace it without
  touching any workflow.

### Tests added (35 new; totals 131 + 104)
LocalHeuristicAiProvider (frame-07-style extraction with titles/deadlines/durations,
explicit duration/deadline parsing tables, project-name matching, project-scoped
citations with a decoy project, no-match fallback, determinism), AiService on SQLite
(review-first default, shared provenance on accept, auto-add labeling, persisted answers
with exact citations, note-edit and resource-delete invalidation flowing to Needs review,
task-level review flags), Chat ViewModel (plan/question intent tables, review flow
end-to-end incl. edit + dismiss, auto-add path, project Q&A with citation navigation
to the selected resource, scope placeholder, unscoped-question guidance, plan drafting
and auto-apply with undo, Escape layering), Settings permissions independence +
persistence round-trip.

### Verification
```
dotnet format --verify-no-changes   # clean
dotnet build -warnaserror           # 0 warnings
dotnet test                         # 131 + 103 passed (1 screenshot skip by design)
# clean-profile launch              # migrations 1–7 applied
```

### Screenshots
`docs/implementation/screenshots/phase7/` — frame-07 chat review over the calendar and
frame-08 AI permissions, plus refreshed shell/plan/sort/project screens, both resolutions.

### Problems discovered during self-review
- The sentence splitter broke on "Ms. Rivera" (honorific periods) — fixed with a
  lookbehind; caught by the frame-07 message test.

### Known remaining limitations
- The heuristic provider does not link extracted tasks to mentioned resources (task
  provenance from extraction carries no sources), so Needs-review on tasks arises via
  answer-style provenance or future providers; the invalidation plumbing is fully tested.
- Chat history is session-only (not persisted) — answers and provenance are persisted.

### Local commit
`4e18e61` — phase 7: implement AI architecture

---

## Phase 8 — Packaging and macOS readiness

### Intended scope
Windows packaging and smoke tests, platform-service review, macOS build preparation,
documentation of remaining macOS validation steps.

### Work completed
- Self-contained Windows publish (`win-x64`, Release) producing `publish/win-x64`
  (~208 MB incl. .NET runtime, Avalonia, Skia, bundled fonts).
- Packaged-app smoke test on a **clean profile** (`BEBOOSTED_DATA_DIR` override): app
  stays alive, creates its data directory, applies migrations 1–7, writes logs.
- macOS build preparation verified from Windows: `dotnet publish -c Release -r osx-arm64
  --self-contained` restores osx-specific natives and produces a 242-file bundle
  (code-ready; execution requires a Mac — see "macOS readiness").
- Platform-service audit (see "macOS readiness" table) and this report's final sections.

### Verification
```
dotnet format --verify-no-changes                                   # clean
dotnet build BeBoosted.slnx -warnaserror                            # 0 warnings
dotnet test BeBoosted.slnx                                          # 131 + 103 passed (1 by-design skip)
dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -o publish/win-x64
BEBOOSTED_DATA_DIR=<temp> publish/win-x64/BeBoosted.exe             # alive; migrations 1–7; db + logs created
dotnet publish src/BeBoosted.Desktop -c Release -r osx-arm64 --self-contained -o publish/osx-arm64
```

### Local commit
`46a4a06` — phase 8: package Windows build and document macOS readiness

---

## Reality Loop (Slices A–H)

### Intended scope
Close the loop between what the user planned and what actually happened, and give a
session one focused surface, using data the app already records: eight slices, A to H,
each shippable alone (`docs/superpowers/plans/2026-11-06-reality-loop-program.md`).
Slices A–D carried no design risk against the approved exclusions. Slices E, F and G
touched that boundary (project ranks, model answers, a term horizon), so each began with
a one-page spec the owner approved before any code:
`docs/superpowers/specs/2026-11-10-project-level-sort-design.md`,
`2026-11-11-margin-questions-design.md` and `2026-11-12-horizon-drawer-design.md`. Each
spec carries a dated **Amended** block for the rulings that came after its approval; the
bodies stand as approved.

The program ran on `feature/reality-loop`, cut from `13a3475` on
`feature/drive-linked-files`, the commit the installed 1.1.0 build comes from. The work
between Phase 8 and `13a3475` (migrations 0008–0014, Google Drive linked Files among it)
has no section in this report. The program's own records are in `docs/superpowers/plans/`:
the progress file (`2026-11-06-reality-loop-progress.md`: decisions, owner rulings, plan
corrections, deferred items), the verification record
(`2026-11-06-reality-loop-program-verification.md`: each gate, review and capture) and
the final whole-branch review (`2026-11-06-reality-loop-final-review.md`).

### Work completed
- **Slice A — outcome ledger and calibrated estimates (migration 0015).** Every `Done`,
  `Needs more time` and `Didn't happen` now writes a `session_outcomes` row in the same
  transaction as the outcome, and a task keeps the estimate the user first gave when
  `Needs more time` replaces the working one. From that ledger `CalibrationService`
  derives three descriptive facts, none of them a score: how far a project's sessions
  overrun their plan, a task's planned-versus-needed history, and the minutes realized by
  weekday and by week over the last eight weeks. The user sees them in three places: the
  planner lengthens a session only when a project's sessions overrun by more than 1.15×
  (capped at 3×, never shorter than the estimate), and its Why line says so; a pencil-gray
  margin note beside ESTIMATE in the whole-task editor (`Past sessions of this task: 2 h 10
  of 1 h 30 planned`); and one line under a plan draft's total (`Your Thursdays have
  realized about 4 h of planned work (last 8 weeks).`). Migration 0015 backfills a ledger
  row for every elapsed one-off Done session, so calibration does not start from zero, and
  a duration never wraps mid-value (its parts are joined with U+00A0).
- **Slice B — coverage and re-slot (no migration).** An open task with a deadline and an
  estimate draws a 2px coverage rule under its Inbox row and its Today rows: graphite for
  the share of the remaining work that is scheduled before the deadline, hatched for the
  shortfall, and, when the task is short of time and due within 14 days, a mono label such
  as `2 h of 5 h before Fri`. Coverage never reorders the user's ranks; among unranked
  tasks the scheduler plans by deadline, then larger shortfall, then capture order.
  Recording `Needs more time` now proposes the remainder at once, as a one-task draft
  (`Re-slot · 40 min left`) in the nearest open slot through the end of the week, unless
  a draft is already open, nothing fits, or the task still has another pending session;
  the first two cases leave a plain notice and keep the task in the Inbox.
- **Slice C — handoff notes and the Desk (migration 0016).** Resolving a session takes an
  optional one-line note, `Where I stopped (optional)`, written in the outcome's
  transaction and kept per session and occurrence date. The task's next session shows it
  first, and that row or block carries a small `NOTE` index tab, the only folio tab outside
  Projects. `D` on a session, or `Open desk` in its menu, opens the Desk: an overlay for
  one session with its scope line (`DESK · Thu, Nov 6 · 9:00 – 10:30 AM`), title, project,
  the previous note under `FROM Tue, Nov 4`, a MATERIALS shelf of the project's Files
  (resources the task cites listed first, with a `cited` chip), a reading-only view of a
  chosen File, a ruled strip of the session's hours with the lime now-dot and no timer, and
  the same outcome controls and note field the rows use. Escape returns focus to the
  session that opened it.
- **Slice D — composer hints and a visible Send (no migration).** While the user types,
  the built-in parser's reading of the text shows under the field as lime-wash chips
  (`Fri`, `2 h`, `DECA`); each has an `×` that drops that attribute from the drafts the
  capture produces, before anything is saved. When the capture model is Ollama or Claude
  the row ends in `preview`, because the model's result may differ and the review list
  stays the authority. A lime `Send` button with a return glyph sits beside the input in
  both the collapsed strip and the expanded panel, and a first-run placeholder shows the
  input's shape until the first capture is sent.
- **Slice E — rank provenance, the project sort and the Week bar (migration 0017).** The
  `#2` chip on Inbox and Today rows opens a flyout of the comparisons that placed the task
  (`Above …`, `Tied with …`, `Below …`, ties on a lime-wash bar), with `Re-rank` at the
  bottom. Once a week, `Sort projects` under the Week header asks `If only one project
  moves forward this week, which should it be?` through the task sort's own comparison
  surface; the answer is a project tier that the scheduler uses only after rank (rank →
  tier → deadline → shortfall → capture order), and the Why line names the project when
  the tier decided a placement. The Week view gains a thin bar of the week's scheduled
  hours per project, in the project accents, with mono labels and no total, percentage or
  target.
- **Slice F — margin questions and folder-linked Files (migrations 0018, 0019).** In a
  note's reading pane the user selects a passage and chooses `Ask about this`. The answer
  is kept beside the passage in a 280px annotation column, level with it, and the passage
  keeps a lime wash; the annotation survives reopening and restarts, is marked Needs review
  when the note changes, and can be removed. Answers still come from the local heuristic
  (model answers are project 2); the surface and the stored anchors are built for them. A
  File can now also mirror a folder on this computer (`Link a folder on this computer`):
  subfolders become groups, `.txt` and `.md` files are indexed, nothing is ever written to
  the folder, and the File syncs when opened and with Sync now. Drive and folder Files
  share one sync core, with Drive as an adapter over it; every existing Drive test passed
  unedited. A folder that holds BeBoosted's own data, or sits inside it, is refused with a
  sentence that says so.
- **Slice G — the Horizon (no migration).** A drawer of the next eight Monday-start weeks
  of deadlines, opened from a chip in the calendar header (`Wk 45 · 4 deadlines`) or with
  `Ctrl+Shift+H`. Each deadline is its own line: title, project chip, a tick at its
  weekday, and Slice B's coverage rule; clicking the title opens the whole-task editor.
  Dragging a line to another week moves the deadline to the same weekday there, while the
  Calendar section shows, with `Undo` on the toast and `Ctrl+Z`. Approvals and deadline
  moves became entries on one undo list (`IUndoEntry`), which Slice H's ledger grew from.
  The Horizon shows no progress, counts or percentages beyond how many deadlines fall in
  the eight weeks.
- **Slice H — the four small holes, and what they uncovered (migration 0020).**
  - *One occurrence of a repeating session* (H1, built in five parts) can be skipped,
    moved or restored from the session editor, from Today (`Change time` on a repeating
    row; a skipped occurrence stays as a muted row with a `skipped` chip and Restore) and
    by dragging an occurrence that is already moved, without touching the rest of the
    series. Coverage, calibration and the Projects rows follow; completion, notes and
    ledger rows stay keyed by the occurrence's original date. Dragging an ordinary
    repeating occurrence on the Week grid still moves the whole series, as in 1.1.0.
  - *Swap or push on drop* (H2). Dropping a session onto another offers `Swap with …`,
    `Push … later` (`Push {n} sessions later` for a chain), `Keep the overlap` and
    `Cancel`, with a dashed ghost of the displaced session; an Inbox task dropped on a
    session gets Push, Keep the overlap and Cancel. Each choice is one transaction and one
    undo entry; a push that would run past midnight is refused and changes nothing.
    External events, pending proposals and sessions with an outcome are never moved.
  - *The session ledger* (H3). One list of the session's last 50 undoable changes, in the
    owner's words (`Marked “Essay” done`, `Moved “Lab app” to Thu 4:00 PM`), read by the
    toast, by `Ctrl+Z` and by the `This session` drawer on `Ctrl+Shift+L`, each row with
    its own `Undo`. Every change in the owner's list is recorded on every surface, and its
    undo puts back exactly what it changed; a deleted task comes back with the same ids,
    with its sessions, completions, exceptions, ledger rows, notes and ranks. A change that
    can no longer be undone says so (`“{title}” has changed since, so this can't be
    undone.`) and leaves the list; one whose refusal can clear keeps its entry. A Save, drop
    or `Change time` that changes nothing writes nothing.
  - *Compact Week cards and date fields* (H4). A short card (under 44px) is one line that
    keeps its status; a crowded card (three or more sharing a time) is its title alone,
    with a mono tooltip. On a squeezed block the checkbox and `…` never give way and chips
    drop out whole (the owner's option A). Every date field reads `Nov 16, 2026` in mono,
    and `—` when empty.
  - *The keyboard path through pickers* (H5). Enter or Space opens every date and time
    picker and puts focus in it, Tab and Shift+Tab move between its columns, and Escape
    closes only the picker.
  - *Two owner rulings* (H6). A failed launch's log entry names its source (`mirrored
    folder`, `Drive`, `stored file`, `web link`) and a local file's extension; the reason
    a draft could not place a task formats its duration as the Why line does.
  - *The launch path*, ruled during the slice (`e0b7db8`, `0dc49c7`, `cdf4662`, `def09fb`,
    `97c6408`, `f652670`). A file in a mirrored folder offers Open only for an allowlist of
    29 types (documents, images, audio and video); everything else, on the File view and
    on the Desk, offers `Show in folder`. Explorer is started by its full path, macOS's
    opener as `/usr/bin/open` with an argument list, and one helper refuses any program
    named without its full path. A failed or refused launch reads `Couldn't open
    '{name}'.` or `Couldn't show '{name}' in its folder.`; the platform's own text goes only
    to the log, and the log leaves out file paths and keeps only a web address's scheme and
    host.
- **Program close — H7 and H8**, built after the owner answered the final review on
  2026-11-16.
  - *H7* (`7a2e087`, `c7afd7c`, `21fc87b`, `6f101da`, `d74448b`). The undo toast has a × button (32×32 hit area, accessible
    name `Dismiss`); Escape does not touch the toast, and its words are not a click target.
    The toast's 10-second timer restarts when the Calendar comes back with the toast still
    showing, so it no longer stays up after a trip to Projects or Settings. A refused
    approval undo uses the stale sentence in two forms: `“{title}” has changed since, so
    this can't be undone.` for one session, `The approved plan has changed since, so this
    can't be undone.` for a plan; a session that now repeats reads `“{title}” now repeats,
    so undoing its approval would delete the whole series.`, and no refusal says "block".
    The owner's copy replaced strings the final review found unapproved or wrong: the
    spoken names `Close the undo list`, `Note from {Tue, Nov 4}: {note text}` and
    `Why {title} is rank {2} this week` (`… on {Tue, Nov 4}` or `… in the week of
    {Nov 3}` for another period); both sorts' finished count reads `1 comparison` in the
    singular; the chat's line reads `…every session stays labeled and undoable
    ({Ctrl+Z}).` with the key text from `IKeymapService`. After a failed trail read the
    rank flyout no longer adds `Placed from an earlier sort; no comparisons this time.`;
    the failure notice stands alone.
  - *H8* (`cb0610f`). Turning Repeats off and on again in the session editor keeps
    an occurrence's stored completion, with its ledger row and note. Before, the re-tick
    cleared the completion and Save then reopened the occurrence. The owner: "An editor
    Save that silently drops a completion, its ledger row and its note, on a path with no
    undo, is data loss."
  - *The owner's copy answers of 2026-11-18* (`4ac1ebb`). A refusal that showed an internal
    id now reads `That session no longer exists.`; Today's conflict mark says `Overlaps
    something else on this day` (the other item can be a synced event, not a session); the
    Change time warning names an untitled synced event `an untitled event`; the Why line's
    placement reason reads `First uninterrupted open stretch`. Today's own rank keeps
    `Why {title} is rank {2} today`; the day form is for navigated days only.

### Architecture and behavior decisions
- **The house shape held across the branch** (final review, section 2). New read models
  (`CalibrationService`, `CoverageService`, `PrioritySortService.GetDecisionTrail`) live
  in Application over the existing repositories; persistence is six additive migrations,
  0015–0020, with 0001–0014 untouched; no NuGet package was added; the only new design
  token is `BrushHatchGraphite`, a hatch drawn in the existing graphite.
- **One funnel per kind of write.** Outcomes from Today rows, Week blocks and the Desk all
  go through `CalendarViewModel.RecordOutcome`, and the ledger row and handoff note are
  written in the outcome's own transaction (`ICalendarMutations.Execute` grew from four
  repositories to seven: the ledger, the notes and the occurrence exceptions).
  `ResourceOpener` is the only code that turns a resource into a launch, and
  `DefaultFileRevealService.Launch` the only place a process starts.
- **One undo list.** Approvals, deadline moves and every change H3 records are
  `IUndoEntry` entries on one list; every undo re-reads what it is about to restore and
  refuses when anything changed since.
- **A view model never constructs an `AvaloniaObject`**, because plain tests run view
  models on pool threads beside the headless session (the Slice E flake, below).

**The owner's rulings that shaped the program**, one line each; the progress file
(`docs/superpowers/plans/2026-11-06-reality-loop-progress.md`) has each in full under
"Decisions" (2026-11-10, 2026-11-11), "Owner rulings, 2026-11-12/13/14", "Open with the
owner" (2026-11-15) and "Owner answers to the final review, 2026-11-16":
- 2026-11-10: calibration is a one-sided overrun factor, floored at 1.0, lengthening only
  above 1.15, with no "actual minutes" question at completion (ruling 3).
- 2026-11-10: a resolved session's ledger row follows its block's date on a move, and
  `planned_minutes` freezes when the outcome is recorded (ruling 1).
- 2026-11-10: the weekday figure covers the 56 days ending yesterday, the weekly figure
  the last eight complete Monday–Sunday weeks; today is in neither (ruling 2).
- 2026-11-10: whole-task completion writes ledger rows only for sessions that have ended
  (ruling 4).
- 2026-11-10: sessions resolved before 0015 are backfilled by amending 0015 (Task A7), and
  durations are joined with no-break spaces (rulings 9, 10).
- 2026-11-10: coverage measures remaining work against pending time and reads block
  outcomes, never the ledger (ruling 8).
- 2026-11-10: the Slice E spec is approved with E3 and E4 in scope (ruling 7); the gate
  runs as separate commands with a self-contained Release publish (ruling 11).
- 2026-11-11: the Desk's File column is reading-only, with `Open in Projects` for anything
  more (C4).
- 2026-11-12: the Slice F spec is approved with five amendments; the Slice G spec with
  four conditions (one line per deadline, an undo that re-reads the task, the `IUndoEntry`
  list, a capture with the Inbox open) and one clarification.
- 2026-11-12: among unranked tasks, deadline comes before shortfall (confirmed).
- 2026-11-12: with nothing new, `Re-sort projects` starts a full sort from scratch.
- 2026-11-12: re-slot notices move to the neutral toast; a failed trail read has its own
  sentence; coverage labels say `today` and `tomorrow` in lower case, and an overdue task
  shows no rule.
- 2026-11-12: a OneDrive online-only file is listed by title and path and never read.
- 2026-11-12: a folder that holds or sits inside BeBoosted's data gets a sentence of its
  own; the migration backfill is checked at Program close on a copy of the real profile,
  never on the live one.
- 2026-11-13: Swap and Push semantics for H2: both gestures, what can and cannot move, one
  transaction and one undo entry per choice.
- 2026-11-13: the mirror's executable list becomes an allowlist, narrowed to 29 types, with
  `Show in folder` on the Desk; imports keep their own, wider list on purpose.
- 2026-11-13: a ruling that supersedes a spec goes in a dated Amended block at its top.
- 2026-11-13: `Ctrl+Z` is off under the editor and the sorts; deadlines move only on the
  Calendar; a dead undo entry is removed with its sentence and never falls through to the
  next (built in H3).
- 2026-11-13: the gate's launch step waits up to 60 s for the main window.
- 2026-11-13: the weekday figures follow a moved occurrence to the date it happened on.
- 2026-11-13: Explorer by its full path, `ProcessStartInfo.ArgumentList` on macOS, one
  launch helper that refuses a bare program name; no platform or developer words in a
  launch notice; failed-launch log entries leave out paths and addresses.
- 2026-11-13: the muted skipped row keeps its chip and Restore at full opacity; Week cards
  have two kinds of compact; H1 is accepted.
- 2026-11-14: the pickers' keyboard gap is fixed in this program (H5); the squeezed Week
  block follows option A; the H3 copy table, `Ctrl+Shift+L` (`⌘⇧L` on macOS) with its
  footer text from `IKeymapService`, approvals in the mockup's words, and what each undo
  must reverse; both failed-launch log fields (H6).
- 2026-11-15 (recorded 2026-11-16): the toast gets a × button and Escape stays out of it;
  the approval refusal takes two forms (both built in H7).
- 2026-11-16: the migration check on the profile copy must pass before `.\bb install`;
  merges stay local, and nothing goes to GitHub without asking the owner.
- 2026-11-16, final review D1–D5: keep the Week's series drag for 1.2.0 (a one-occurrence
  drag opens the next program); build H8 into this install; keep the toast timer fix in
  H7; move the main checkout's untracked files to a backup after diffing each; reword
  "block" out of user copy in H7.
- 2026-11-16, strings: S2, S6 and S7 replaced with the owner's words, and S3 approved with
  its plural fixed (`1 comparison`), all built in H7; the other six approved as built.
- 2026-11-16, backlog: every other item goes to the backlog except B29 (closed by S3) and
  B38 (fixed in H7); B39 and B65 stay visible when the next program is planned.

**The controller's rulings.** Section 4 of the final review
(`docs/superpowers/plans/2026-11-06-reality-loop-final-review.md`) lists, one line each,
every ruling the controller made while executing that the owner had not explicitly
approved: R1–R159, 51 of them told to the owner at the time and 108 not recorded as told.
The owner approved them as a whole on 2026-11-16, with notes on R72 (see "Known issues
and technical debt") and R81 (see "Known remaining limitations" below).

### Tests added (totals 1,561 + 2,173 passed / 25 skipped)
**Baseline, checked.** The plan's baseline, 756 + 808 passed / 4 skipped, is the count the
Drive verification record took with version 1.1.0 (`11c9e91`). The commits after it, up
to `13a3475`, added 24 test cases (15 facts and 9 inline-data rows, read from the diff).
This program's first run measured 1,588 passed / 4 skipped across both projects at
`13a3475`, which is 1,564 + 24; by the same reading of the diff that is 773 + 815 / 4
skipped (17 of the 24 in `BeBoosted.Tests`, 7 in `BeBoosted.Desktop.Tests`). The split by
project at `13a3475` was never measured.

At the Slice H gate (`7d47a18`) the counts were 1,530 + 2,112 passed / 25 skipped: 2,054
more passing test cases than at `13a3475` (757 + 1,297) and 21 more opt-in screenshot
captures, which skip unless `BEBOOSTED_SCREENSHOT_DIR` is set. After H7, H8 and the
owner's copy answers, at the Program-close gate (`aab8d0a`): 1,561 + 2,173 passed / 25
skipped (31 + 61 more than at the Slice H gate).

What they cover, by slice: migration 0015 and its backfill (a task pointing at a deleted
project included), ledger round trips and cascades, ledger writes inside every outcome,
completion and move path (a failing ledger write rolls the outcome back), the calibration
windows and thresholds, and the calibrated Why line (A); the coverage definition, the rule
on each row kind, the unranked order, and the re-slot with its two notices (B); notes in
the outcome's transaction and on every clear, reopen and move, the `NOTE` tab, the Desk's
Escape order, focus return and outcome funnels, and real pointer clicks on flyout actions
(C); the phrase-parser tables, dismissals applied before auto-add, the `preview` tag, Send
and the placeholder (D); the decision trail, the flyout headings, the project sort's
session, save failure and retry, the scheduler order with tiers, and the Week bar's sums
and spoken name (E); anchors and their cascade trigger, the question-led passage answers,
card placement, the folder reader (shared reads, junctions, permissions, unreadable
children, online-only files), the open path's refusals, with every existing Drive test
unedited (F); the eight-week read model, the chip text, the drawer's Escape layering, and
deadline drag, drop rules and undo (G); occurrence exceptions on SQLite and on every
surface, Swap and Push with their undo, each ledger entry's undo (for a deleted task, a
dump of every table before the delete and after the undo, compared whole), compact cards
and the squeezed-block layout at three window sizes, real key events in every picker, and
launch notices and log fields (H). Tests are sentence-named xunit.v3 facts; SQLite tests
run on `TempDatabase`; every error-path test was shown able to fail before it was trusted
(for B2, whose tests were written after the code, by 13 targeted mutations afterwards).

### Verification
Each slice gate ran as separate commands, one at a time: `dotnet format BeBoosted.slnx
--verify-no-changes`, `dotnet build BeBoosted.slnx -warnaserror` (0 warnings every time),
each test project alone, a self-contained Release publish for win-x64, a launch of the
published app on a fresh disposable profile (`BEBOOSTED_DATA_DIR`) checking the log for
the slice's migration and for warnings, and the captures. Counts are `BeBoosted.Tests`
passed + `BeBoosted.Desktop.Tests` passed / skipped.
```
Slice A  2026-11-10  8187e9c   849 +  825 /  5   migration 15 applied; exit 0
Slice B  2026-11-10  44e1e0b   882 +  870 /  7   no migration of its own; exit 0
Slice C  2026-11-11  4403eff   938 +  940 /  9   migration 16 applied; exit 0 (three launches)
Slice D  2026-11-11  206dabc   961 +  982 / 10   no migration of its own; exit 0
Slice E  2026-11-11  1a4ca5d  1009 + 1051 / 13   migration 17 applied; exit 0; Desktop failed
                                                 one test on its first run, passed on rerun
                                                 (cause found and fixed in 7437a6c)
Slice F  2026-11-12  0334fa3  1167 + 1215 / 15   migrations 18 and 19 applied; exit 0
Slice G  2026-11-12  23288fd  1184 + 1422 / 18   no migration of its own; exit 0 on the second
                                                 launch (the first start had no window at 5 s)
Slice H  2026-11-16  7d47a18  1530 + 2112 / 25   migration 20 applied; window at 5.6 s; exit 0
Program close
         2026-11-18  aab8d0a  1561 + 2173 / 25   no migration of its own; window at 3.3 s; exit 0;
                                                 Desktop run in two halves (1100 + 1073)
```
- **Migration check on a copy of the real profile**, before `.\bb install` (owner,
  2026-11-12 and 2026-11-16): **passed** (2026-11-17, with the build at `8066edc`; the
  copy answers that followed touch no schema, and the owner ruled the check still valid).
  The copy started at schema version 14 (`drive_linked_files`) and the 1.2.0 build moved it
  to 20, migrations 15–20 in order; integrity and foreign-key checks were clean before and
  after, and every existing table kept its row count. The A7 backfill wrote 17
  `session_outcomes` rows, one per one-off session marked Done and ended; the 3 completed
  repeating occurrences are not backfilled, as the A7 ruling specifies, and still count in
  the weekday realization figures, which read occurrence completions directly. The live
  profile was only read, to make the copy, and the copy was deleted.
- **Version 1.2.0 and `.\bb install`:** installed 2026-11-18 from `aab8d0a`. The installer
  backed up the database to `%LOCALAPPDATA%\BeBoosted\backups\20261118-130347` before
  replacing files and reported success; the installed `BeBoosted.exe` reports
  `1.2.0+aab8d0a`. The live profile moves to schema 20 the first time the owner opens the
  installed app (the post-install checks in the progress file).
- **Reviews.** Every task's diff had an independent review and every fix round a scoped
  re-review before the task counted as done; the verification record has each verdict.
  The final whole-branch review (`13a3475..f8e2442`, read-only) triaged 85 deferred items:
  none to fix before 1.2.0, 67 for the backlog, 18 needing no action. The owner then
  pulled three into this release: the toast timer and the trail-read line (H7) and the
  Repeats re-tick (H8).
- **Not verified here**, and listed in the verification record: the real Windows popup
  windows (the drop flyout and every picker), the operating system's drag loop on the
  Horizon, a live `Didn't happen` click, OneDrive with its client running, 200% scaling, a
  screen reader, and macOS. The owner's eleven post-install checks (progress file) cover
  what the headless tests cannot show.

### Screenshots
Headless captures at 100% scaling, reviewed against the reference frames in
`docs/design/mockups/reality-loop/` at each gate; the verification record lists each
difference from the frames.
- `docs/implementation/screenshots/A/` — the editor's margin note; the plan draft's
  reality line on Today and on Week (1440×960, 1280×800).
- `docs/implementation/screenshots/B/` — coverage rules on Today and in the Inbox; the
  re-slot row (1440×960, 1280×800).
- `docs/implementation/screenshots/C/` — the `NOTE` tab on Week (outcome flyout open) and
  on Today; the Desk (1440×960, 1280×800, 1100×720).
- `docs/implementation/screenshots/D/` — the composer's hint chips and Send, expanded and
  collapsed; the first-run placeholder.
- `docs/implementation/screenshots/E/` — the rank flyout from the Inbox and from Today;
  the project sort, its result, and the Week header with the sort action; the Week bar
  (twelve captures, overlays also at 1100×720).
- `docs/implementation/screenshots/F/` — margin questions, with a pinned passage; a
  folder-linked File, and its missing-folder state.
- `docs/implementation/screenshots/G/` — the Horizon at three sizes, empty, mid-drag, with
  the Inbox open, and with the undo toast clear of both drawers.
- `docs/implementation/screenshots/H/` — one occurrence moved and one skipped on Today,
  the moved one on Week, and the session editor's occurrence section; the swap-or-push
  flyout; the `This session` ledger, empty, and with the toast above the drawers; compact
  Week cards; date fields (sixteen captures).

### Problems discovered during self-review
- **Five defects in the installed 1.1.0 build**, found by this program's reviews and fixed
  on this branch, each with tests (verification record, Slices C and H; final review,
  section 3, item 7):
  - Flyout action buttons on Today rows and Week blocks (`Didn't happen`, the Save of
    `Needs more time`, Approve) closed their popup before their command ran, so they most
    likely did nothing when clicked (since `8562aff` / `9bbf2d9`). The close is now posted
    to run after the command (`4403eff`). Reasoned from Avalonia's code and the headless
    tests; post-install check 3 is the live click.
  - Saving the whole-task editor on an open task re-ran the aggregate reopen and cleared
    the Done outcome of every one of its sessions (since `9bbf2d9`); on this branch it
    would also have cleared their ledger rows and notes. Fixed in `40875d5`.
  - Escape inside a date or time picker in the whole-task editor closed the editor and
    discarded every unsaved edit (fixed in `654294a`).
  - Undoing an approval deleted a session that had since been marked Done, Needs more time
    or Didn't happen, outcome and all; in 1.1.0 only while the approval's toast showed. The
    undo is now refused (`cd6279d`).
  - On the Week grid, Enter on a repeating occurrence moved focus to the series' first
    block in the week, so a second Enter completed another occurrence (since `4f16144`;
    fixed in `7279e43`).
- **Caught before any build carried them:**
  - Slice A's review: a resolved session moved to another day left an orphan or duplicate
    ledger row. The row now follows the block's date in the move's own transaction.
  - Slice E's intermittent Desktop failure, about one run in three:
    `ProjectsViewModel.BrushFor` made a `SolidColorBrush` on pool threads in plain tests,
    which could make a pool thread Avalonia's UI thread between headless tests. Fixed in
    `7437a6c` with an immutable brush; a test that failed before the change pins it.
  - H1: between `f7bd5fc` and `defe898`, six paths on Today and Projects wrote to the
    wrong occurrence when one had been moved onto a day its series also occurs on. All six
    lived only in unreleased code; `defe898` fixed them, each with a test that fails
    without its fix.
  - H4c: a block whose tooltip switched between two controls threw on the third hover, and
    a fourth throw within 30 seconds would have closed the app (fixed in `98d590a`).
- **The harness's memory stops.** This machine runs short of memory, and the harness
  stopped full test runs: background runs twice on 2026-11-10, implementers' full Desktop
  runs during G2, H1d and the H4 fix round, and, from H3d on, every implementer's full
  Desktop run. From H3d on the controller ran every full Desktop suite itself, alone, and
  committed only on green. One of those runs (H3e) was stopped too; the owner chose to
  hold, then to continue, and the rerun was green. The gates ran one command at a time for
  the same reason.

### Known remaining limitations
- Calibration is descriptive and per project; it does not learn per weekday or per task
  kind.
- Calibration is an overrun factor; the app never learns that a task was over-estimated.
- The re-slot proposes within the current week only, and never when a draft is already
  open.
- The Desk's File column is a reading-only view of one File (the owner's ruling of
  2026-11-11, C4): its title, its resources listed flat, note text in the reading serif,
  `Open` for links and stored files (`Show in folder` for a mirrored item whose type is off
  the allowlist), and `Open in Projects` for anything more. Nothing can be edited or
  synced from the Desk; that happens in Projects.
- Live hints are the heuristic's preview even when a model performs the capture.
- Project tiers only break ties; a user who wants projects to drive ordering still ranks
  tasks.
- With nothing new since the week's saved order, `Re-sort projects` starts a full sort from
  scratch, and completing it replaces that week's project comparisons and ranks; Escape
  writes nothing (the owner's ruling of 2026-11-12). The Slice E verification record's
  line that the action is disabled predates that ruling.
- Margin answers are heuristic until project 2 lands; the surface and anchors are built for
  it.
- The Horizon moves deadlines only to the same weekday of another week.
- The ledger is session-only and does not survive restart.
- A file first listed while online-only is not content-indexed after it is downloaded,
  until it is edited or renamed (owner, 2026-11-14).
- On a date field reached by Tab, a screen reader may say the field's name twice (the field
  and its inner button both carry it); this cannot be checked without a screen reader
  (owner, 2026-11-14).
- Undoing a deleted task does not bring back pending plan proposals for it; drafts are
  transient (owner, 2026-11-14).
- Inside an open date or time picker a screen reader hears nothing: the picker's columns
  have no accessible name or role, and the arrows change the value silently. This is
  Avalonia's picker as it is; the keyboard path through a picker is a sighted one
  (recorded 2026-11-14).
- Undoing a task's deletion does not restore the undo of the approval that scheduled its
  sessions: the delete already removes that approval's undo (recorded 2026-11-14).
- Undoing an older change out of order can be refused for good when a newer change removed
  what it needs. Undoing a session's removal after its task was deleted removes that
  entry, and the task's later restore lacks that session. Undo the newer change first
  (recorded 2026-11-14).
- An 8.3 short name or a symlinked spelling of the data directory gets past the check that
  refuses linking BeBoosted's own data folder. The folder picker returns long names, so
  this takes deliberate effort (owner, R81, 2026-11-16).

Each slice's further limitations and unverified points are in the verification record;
the backlog the owner accepted on 2026-11-16 is section 1 of the final review.

### Local commit
Branch `feature/reality-loop`, cut from `13a3475`; final head
`411ca0c` (the Program-close gate and the installed build at `aab8d0a`). The slice gates passed at `8187e9c` (A),
`44e1e0b` (B), `4403eff` (C), `206dabc` (D), `1a4ca5d` (E), `0334fa3` (F), `23288fd` (G)
and `7d47a18` (H); the verification record lists every task's commits. Merged locally
on 2026-11-18, `feature/drive-linked-files` into `main` first (`62956fe`) and then
`feature/reality-loop` (`2dcdd24`), each with `--no-ff`; the hashes are recorded by the
commit after them on `main`. Nothing goes to GitHub without the owner's say (2026-11-16).

---

## Project Workspaces (Slices A–D)

### Intended scope
Turn projects from "deliberately simple" contexts into workspaces, keeping the calendar
first and Files as the storage and sync unit
(`docs/superpowers/specs/2026-11-30-project-workspaces-design.md`, plan
`docs/superpowers/plans/2026-11-30-project-workspaces-program.md`). Four slices, each
shippable alone: A the Board, B areas, status and moves, C sections with Tracker items
and task links, D Sequence, Log and Writing sections with card attachments. The
progress-metric exclusion stands: section rings were mocked and declined (2026-11-30),
and nothing in the program shows a percentage, ring, bar or score, or changes an item's
status on its own. The program's records are in `docs/superpowers/plans/`: the progress
file (`2026-11-30-project-workspaces-progress.md`) and the verification record
(`2026-11-30-project-workspaces-program-verification.md`). Captures are in
`docs/implementation/screenshots/PW-A` to `PW-D`.

### Work completed
- **Slice A — the Board (migration 0021).** A project page with a header, a section rail
  (`Board` first), the center and a condensed `THIS PROJECT` column. The Board shows every
  card from the project's Files in the folio treatment: File chips, search (200 ms,
  matching custom titles), a pinned row, rename (a linked card writes `custom_title`,
  which sync never touches), Add with a File question, and Move to… within the card's
  File. `bb seed <folder>` seeds a fictional sample into a disposable profile and refuses
  any folder it didn't make.
- **Slice B — areas, status, moves (migration 0022).** Areas group the index (rename,
  reorder, delete moves projects to No area); projects are Active, Paused or Done (Done
  collapse into `Done · n`) and carry an optional target date. A File moves to another
  project with its documents (the File row is the commit point; bytes follow through the
  existing `ResourceLayoutReconciler`; documents in use move at next launch). Cards move,
  one or a selection, to another File in this or another project; synced cards refuse.
- **Slice C — sections and items (migration 0023).** `+ Section` adds Trackers: named
  items with a status (Planned, In progress, Done, Dropped), a labelled number, spec
  text, the item panel with its session evidence and linked tasks. A task links to one
  item through the whole-task editor's `ITEM` field (same project only, checked in the
  task's transaction). Completing an item's last open linked task offers, where the
  completion happened, to mark the item done; the owner decides.
- **Slice D — Sequence, Log, Writing, attachments (migration 0024).** Sequences: numbered
  steps with checkboxes, spec text and linked-task lines. Logs: dated entries with a
  result, a unit and a direction, summarized `LATEST … · BEST …`. Writing: one long
  note in the existing note reader, margin questions included, created with its Note in
  an ordinary File. Board cards attach to items (chips on steps, the Tracker's `CARDS`
  count, first in the Desk's MATERIALS); a move to another project detaches them in the
  same unit and says so.
- **Program close.** Owner rulings: the Slice D wording; a Log's `Result label`; a
  Writing section's Note can't leave its project (card or File move, refused before any
  write); Writing gets `Edit` / `Done` with a plain editor that saves through
  `UpdateNote` on Done, blur, leaving the section or page, every 30 s while dirty, and on
  window close; the Log's add-entry row takes an optional note. Items, steps and Log
  entries can be deleted (confirmed on the page's card), and a Log entry edits in place.
  A save that keeps failing asks before leaving. Migration 0025 indexes attachments and
  task links.

### Architecture and behavior decisions
- Every multi-row change is one `IProjectMutations` unit (File move plus attachment
  detach; Writing section plus its Notes File and Note). Migrations are additive and
  forward-only, one transaction each; foreign keys are enforced (attachments cascade with
  item or resource, task links set null).
- The reconciler, `ResourceLayout` and `LocalResourceStorage`'s reservation rules are
  unchanged. Moves refuse unsafe shapes (unclaimed folders, Done targets, linked Files)
  before reserving anything.
- The Board's File chips are not pills: they match the Calendar's
  `ToggleButton.horizonChip` (Height 28, `RadiusButton`, padding `10,0`), per the owner's
  2026-11-30 ruling. A5's 15px fully rounded chips did not survive A6.
- Desktop test runs are throttled to 2 xUnit threads and split (non-Ui, Ui A–M, Ui N–Z)
  for this machine's memory. The final review traced the A–M memory pressure to the
  Board's static thumbnail cache, now capped at 64 card-width bitmaps.

### Tests added (totals 1,849 + 2,753 passed / 53 skipped)
From the 2026-11-30 baseline (1,561 + 2,173 / 25): 288 BeBoosted.Tests and 580 Desktop
tests, covering migrations 0021–0025 and their column lists, repository round trips on
real SQLite, move atomicity with database and disk snapshots, cross-project guards,
view-model transitions (one reload and one notice per mutation) and headless UI. The
53 skips are opt-in screenshot captures.

### Verification
Pre-merge gate at `d150e44` (2026-12-08): format clean; `build -warnaserror`
0 warnings; BeBoosted.Tests 1,849 passed; Desktop non-Ui 1,848, Ui A–M 375 (15
skipped), Ui N–Z 530 (38 skipped); Release launch on a disposable profile applied
migrations 21–25 and exited 0. Each slice gate is in the verification record.

### Problems discovered during self-review
Every task had an independent review; the final whole-branch review found four
Important issues. Fixed: the item panel saved its rounded display number on close; app
close could lose up to 30 s of Writing edits; the Board's thumbnail cache could hold
about 175–300 MB. The owner then ruled on the parked items, and they shipped in the
second close pass. A pre-merge review of the last pass found that Escape did not keep
Frame 06's confirmation cards or the index's area-delete card; fixed with tests.
A last fix round: cards open with focus on Keep, a Log row keeps typed text through an
outside refresh, and the Tracker header re-decides its layout on resize. Deferred items
are in GitHub issue #3.

### Known remaining limitations
- A reload while a Log row is in edit mode keeps the typed text (fixed 2026-12-08), but
  the first click on the edit row's date button after typing can be lost. Other
  deferred items are in GitHub issue #3.
- Window close saves a dirty Writing editor best-effort; a failure there is only logged.
- Moving a linked File during a sync can leave empty group folders under the old
  project (nothing moves); Move File is disabled while that File syncs.

### Local commit
Branch `feature/project-workspaces`, cut from `main` at `7c375bc`; code head `d150e44`. Slice gates: A `20aa25c`, B `2297ef1`, C `634b198`, D `7c2bff7`. Not merged
or pushed; both are the owner's decision.

---

## Functional inventory

| Workflow | Status | Notes |
|---|---|---|
| Application shell (rail, top bars, composer) | Complete | |
| Today view | Complete | computed timeline, current-time indicator, capacity summary |
| Week view | Complete | 7 lanes, Monday start, lime today chip |
| Inbox (drawer, badge, empty state) | Complete | |
| Task capture / edit / completion | Complete | edit flyout incl. project assignment |
| Fixed commitments (local, weekly recurrence) | Complete | series-level edits; one occurrence can be skipped, moved or restored (Reality Loop H1) |
| Dragging and resizing | Complete | 15-min snap, Alt = 5-min; drop-from-Inbox with preview slot |
| Keyboard block movement | Complete | ↑/↓ move, Shift resize, ←/→ day, Enter outcome, Delete remove |
| Priority Sort (adaptive, ties, undo, early exit) | Complete | deterministic engine, estimated progress strip |
| Ties and ordinal ranks (Today/Week scoped) | Complete | dense ranks, tier groups, Inbox rank chips |
| Plan proposals and approval | Complete | per-block + Approve plan, Why evidence, discard |
| Undo (10 s toast + session Ctrl+Z/⌘Z) | Complete | approval undo stack |
| Conflicts | Complete | hatching + emphasis on blocks and proposals; user-resolved |
| Projects (index, sparse detail view) | Superseded | by Project Workspaces |
| Project workspaces (areas, status, target date, Board, sections, attachments) | Complete | Project Workspaces Slices A–D |
| Project Files (tactile folios) | Complete | flat by construction |
| Resources (document/link/note/image) | Complete | app-controlled byte storage, previews, open/reveal |
| Provenance (Used by / Cited in, Needs review) | Complete | populated by AI answers/tasks |
| AI task-review flow (frame 07) | Complete | review-first, inline title edit, dismiss, Add all |
| AI permissions (frame 08) | Complete | separate persisted radio groups + External events "Coming later" |
| Project-scoped Q&A with citations | Complete | citation chips navigate to the exact resource |
| Settings persistence | Complete | last view, window placement, AI permissions |
| Window/view restoration | Complete | size/position/maximized with off-screen guard |
| External calendar connections | Deferred (by scope) | model + provider fields reserved |
| Network AI provider | Deferred (by scope) | `IAiProvider` port ready |

## Data model and migrations

**Tables** (all STRICT): `settings` (0001); `tasks` (0002 — durations as minutes,
ISO dates, constraints, recurrence encoding, origin, provenance id, completion);
`calendar_blocks` (0003 — task FK cascade, wall-clock date/start/end, kind, recurrence,
reserved provider/external_id/sync_state, outcome); `comparisons` + `priority_ranks`
(0004 — period-keyed); `planning_proposals` + `proposed_blocks` (0005 — cascade, Why
evidence columns); `projects` + `project_files` + `resources` (0006 — cascades,
index_text); `ai_provenance` + `ai_provenance_sources` + `ai_answers` (0007 — cascades).

**Reality Loop tables (0015–0020)**, all additive (see "Reality Loop (Slices A–H)").
Migrations 0008–0014 come from the work between Phase 8 and `13a3475` and are not
described in this report.

**Project Workspaces tables (0021–0025)**, all additive (see "Project Workspaces (Slices A–D)").
- `0021_board_cards` — card pins and `resources.custom_title`.
- `0022_areas_and_project_status` — `areas`; `projects.area_id` (set null), `status`
  (0 Active, 1 Paused, 2 Done) and `target_date`.
- `0023_sections` — `project_sections` and `section_items` (cascade with project and
  section); `tasks.section_item_id` (set null).
- `0024_logs_writing_attachments` — `log_entries` (cascade with section);
  `project_sections.note_resource_id` (set null), `result_unit`, `higher_is_better`;
  `item_attachments` (cascade with item and resource).
- `0025_section_indexes` — indexes on `item_attachments(resource_id)` and
  `tasks(section_item_id)`.
- `0015_outcome_ledger` — `session_outcomes` (one row per resolved session and occurrence
  date; cascades with its block and task, project set null) and
  `tasks.original_estimate_minutes`; backfills the estimate, and a Done row for every
  elapsed one-off local Done session.
- `0016_session_notes` — `session_notes`, one handoff note per block and occurrence date;
  cascades with its block.
- `0017_project_ranks` — `project_comparisons` + `project_ranks`, the weekly project sort
  keyed by planning period; cascades with the project.
- `0018_answer_anchors` — `ai_answers.anchor_resource_id`, `anchor_text`, `anchor_offset`
  and a trigger, so deleting an anchored note removes its annotations and their
  provenance.
- `0019_linked_source_kind` — `project_files.link_kind` (`drive` or `folder`; existing Drive
  Files set to `drive`) and `folder_root`, plus folder item paths on resources and groups
  and a modified time on resources.
- `0020_occurrence_exceptions` — `occurrence_exceptions`, one skipped or moved occurrence
  per block and original date; cascades with its block.

**Migrations:** forward-only embedded SQL, applied in order inside per-migration
transactions, recorded in `schema_migrations`; re-runs are no-ops; a failing migration
rolls back and surfaces a startup error window. Covered by fresh-database, reopen,
idempotence, ordering, and rollback tests.

**Resource bytes:** `resources/<resource-guid>.<ext>` under the app data root via
`IResourceStorage`; deletes are best-effort with provenance invalidation.

**Recovery/error behavior:** migration failure → dedicated error window (no crash);
missing resource bytes → index state Failed; malformed settings values fall back to
defaults (tested).

**Future synchronization:** repositories are interfaces; blocks carry provider,
external id, and sync-state fields; ids are GUIDs — a sync backend can attach without
remodeling.

## Quality report

- **Build:** `dotnet build -warnaserror` clean across all 6 projects (Debug and the
  Release publishes).
- **Tests:** at the Reality Loop's close, BeBoosted.Tests
  1,561 passed; BeBoosted.Desktop.Tests
  2,173 passed / 25 skipped (the skips are the opt-in
  screenshot captures, which run only with `BEBOOSTED_SCREENSHOT_DIR` set). At Phase 8 the
  totals were 131 + 104 (103 passed, 1 skip); at `13a3475`, 1,588 passed / 4 skipped. Two
  parallel-execution flakes were found and fixed during the Phase gates (pool-scoped
  SQLite cleanup; lazy brush creation; suites re-run 3–5× to confirm stability), and a
  third in Slice E (a brush made on a pool thread; see "Reality Loop (Slices A–H)").
- **Analyzers/format:** `dotnet format --verify-no-changes` clean; xUnit analyzers
  enforced (warnings-as-errors).
- **Accessibility/keyboard:** automation names on all icon-only and templated controls;
  real radio semantics (rail, segmented switch, settings); graphite+lime
  `:focus-visible` everywhere; Escape/Ctrl+J/Ctrl+Z/e.a. global gestures; full keyboard
  paths for sort (←/→/T/Backspace/Esc) and block movement; 11px metadata floor.
- **Visual regression:** headless screenshot suite at 1440×960 and 1280×800 per phase
  (`docs/implementation/screenshots/phase1..7`), reviewed against the design frames each
  gate; assertions cover rendered block counts, drawer/task rows, and state text rather
  than raw pixels.
- **Performance observations:** startup migration + first render < 1 s on the dev
  machine; reloads rebuild day collections (hundreds of rows max) without measurable
  lag; the 60 s now-indicator tick mutates one property (no collection rebuild).
- **Local-first/offline:** no network calls anywhere at runtime; fonts bundled; clean
  profiles exercised via `BEBOOSTED_DATA_DIR` in every phase gate.
- **Security/privacy:** all data under the user's local app-data directory; no
  telemetry, accounts, or secrets; logs contain operational events only; `.gitignore`
  excludes databases/logs; imported resource bytes stay in the app-controlled store.

## Visual comparison

| Design frame | Implemented screen | Screenshot (1440×960; 1280×800 alongside) | Intentional differences | Remaining material differences |
|---|---|---|---|---|
| 01 Today | Calendar · Today | `phase3/shell-calendar-today-1440x960.png` | 11px metadata floor; "1 h 30 min" duration wording; scrollable 6:00–23:00 range | Today lane spans full width (mock leaves a wide right margin) |
| 02 Week + Inbox | Calendar · Week + drawer | `phase3/shell-calendar-week-1440x960.png`, `phase2/shell-inbox-drawer-1440x960.png` | selection checkboxes replaced by drawer footer actions (Plan…, Priority Sort) | — |
| 03 Priority Sort | Sort overlay | `phase4/priority-sort-comparison-1440x960.png` | progress strip is an explicit estimate; Backspace = back | results stage is an addition (mock implies next comparison only) |
| 04 Plan draft | Draft + summary panel | `phase5/plan-draft-1440x960.png` | "Review on calendar" omitted (calendar is the review surface); Why lives with Approve/Remove in one flyout | — |
| 05 Project | Project detail | `phase6/project-detail-1440x960.png` | — | — |
| 06 Project File | File view | `phase6/project-file-1440x960.png` | document preview shows an info card, not fake page lines | — |
| 07 AI review | Expanded chat | `phase7/chat-task-review-1440x960.png` | per-row edit = inline title editing | background not dimmed behind the panel |
| 08 AI permissions | Settings | `phase7/shell-settings-1440x960.png` | About card appended | — |

## Windows delivery

- **Prerequisites:** Windows 10/11, .NET SDK 10.0.1xx (dev only; the package is
  self-contained).
- **Develop/run:** `dotnet run --project src/BeBoosted.Desktop`
- **Test:** `dotnet test BeBoosted.slnx`
- **Publish:** `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64
  --self-contained -o publish/win-x64`
- **Output:** `publish/win-x64/BeBoosted.exe` (+ runtime files, ~208 MB).
- **Smoke-test result:** packaged app verified on a clean profile — window shown,
  data directory created, migrations 1–7 applied, logs written.
- **Known Windows limitations:** no installer/MSIX (folder deploy); no code signing;
  per-monitor DPI mixes approximate window-position restore; display-scaling beyond
  100% was not manually exercised this run (Avalonia logical units + manifest are in
  place).

## macOS readiness

**Code-readiness status (all code-ready, none macOS-executed):**

| Boundary | Implementation | State |
|---|---|---|
| App data location | `DefaultAppDataPaths` → `~/Library/Application Support/BeBoosted` | code-ready |
| Keyboard conventions | `DefaultKeymapService` → ⌘-gestures + ⌘J/⌘Z bindings; the ledger on ⌘⇧L | code-ready |
| Open/reveal files & URLs | `DefaultFileRevealService` → `/usr/bin/open` / `/usr/bin/open -R` by full path, arguments in `ArgumentList` | code-ready |
| Fonts/rendering | bundled TTFs + Skia (no GDI dependence) | code-ready |
| Window restore | Avalonia `Screens` APIs (no Win32 calls) | code-ready |
| Packaging | none yet (`.app` bundle required) | requires macOS |

**CI/build status:** no CI is configured (local-only repo by design); `dotnet publish
-r osx-arm64` succeeds from Windows and would be the CI compile gate.

**Commands to run on a Mac:**
```
dotnet test BeBoosted.slnx
dotnet run --project src/BeBoosted.Desktop
dotnet publish src/BeBoosted.Desktop -c Release -r osx-arm64 --self-contained -o publish/osx-arm64
```

**Packaging/signing/notarization checklist (requires execution on macOS):**
1. Wrap the publish output in `BeBoosted.app/Contents/{MacOS,Resources}` with an
   `Info.plist` (bundle id e.g. `com.beboosted.app`, `LSMinimumSystemVersion`) and icns.
2. `codesign --deep --options runtime` with a Developer ID certificate; add the
   hardened-runtime entitlements Avalonia needs (JIT).
3. `xcrun notarytool submit … --wait`, then `xcrun stapler staple BeBoosted.app`.
4. Verify Gatekeeper launch, ⌘ shortcuts, menu conventions, Retina rendering,
   `open -R` reveal, and window restore across displays.

**Cannot be truthfully verified from Windows:** runtime behavior, native menu/keyboard
feel, Retina rendering, signing/notarization, and `.app` packaging.

**Reality Loop note (the owner, 2026-11-13).** The macOS branch can only be checked by
inspecting the `ProcessStartInfo` it builds. The launch path starts `/usr/bin/open` by its
full path (`/usr/bin/open -R` to show a file in its folder), with each argument added to
`ProcessStartInfo.ArgumentList` rather than written into one string, and the tests read
the command the service builds without running it. The ledger's shortcut and the chat's
undo key are displayed through `IKeymapService`, so macOS shows `⌘⇧L` and `⌘Z`
(`DefaultKeymapService` writes the first in the macOS menu order, `⇧⌘L`). Nothing in the
Reality Loop program ran on macOS.

## External calendar integration path

- **Adapter surface already present:** `ICalendarBlockRepository` +
  `CalendarService.GetOccurrences` are the only read paths the UI uses; blocks carry
  `Provider` (`"local"` today), `ExternalId`, and `SyncState` reserved fields;
  `CalendarBlock.IsExternal` already refuses edits to non-local events.
- **Exact future boundary:** implement a provider service that materializes read-only
  external occurrences (busy time) into the occurrence stream and, optionally, creates
  BeBoosted-owned events remotely; the settings frame already reserves the "External
  events" permission group. No UI or scheduling code changes are required to add
  read-only availability — the scheduler consumes occurrences regardless of provider.
- **Confirmation:** no live provider was added; nothing performs network calendar I/O.

## Known issues and technical debt

| Severity | Issue | Impact / evidence | Recommended next action |
|---|---|---|---|
| Low | Runtime settings-write failure (disk full) would surface as an unhandled exception | theoretical; settings writes are tiny | global exception handler + toast |
| Low | Blocks < ~20 min render at 18px min height and can visually brush the next block | cosmetic (phase 5 screenshot) | cap min height to actual duration at small scales |
| Low | A Week drag of an ordinary repeating occurrence moves the whole series, while Today's `Change time` moves only that occurrence (per-occurrence skip and move came with Reality Loop H1) | kept for 1.2.0 (owner, D1, 2026-11-16) | opens the next program: the Week drag moves one occurrence |
| Blocks project 3 | An unknown `link_kind` fails the whole project's load (R72) | fine for 1.2.0, since no third kind exists; an older build opening a newer profile would lose the whole project (owner, 2026-11-16) | before a third kind (GitHub) is added, load an unknown kind as a read-only File with its own status line |
| Low | The Horizon marks the current week by color alone (B39) | breaks the app's own rule; keep visible when the next program is planned (owner, 2026-11-16) | at minimum, the accessible name says "this week" |
| Low | Focus is lost when the undo toast hides (B65) | keep visible when the next program is planned (owner, 2026-11-16) | return focus when the toast hides |
| Low | Project rename/delete lack UI affordances (service + tests exist) | management via UI not possible yet | context menu on project cards |
| Low | Extracted tasks are not linked to mentioned resources (no sources on extraction provenance) | Needs-review on tasks only via richer providers | let providers return source refs |
| Info | `CalendarViewModel` is the largest ViewModel (2,259 lines at `37fb951`, before H7; 1,511 at `13a3475`) | readability | extract a PlanDraft sub-ViewModel |

The Reality Loop's own limitations are listed in its section ("Reality Loop (Slices A–H)",
"Known remaining limitations"). Its backlog, which the owner accepted on 2026-11-16, is
section 1 of `docs/superpowers/plans/2026-11-06-reality-loop-final-review.md` and the
"Deferred" list of the progress file.

## Deferred scope (intentional exclusions)

Habits/streaks, Constellation and goal maps, dashboard home, project progress/health
metrics, kanban, social/cohort features, dark mode, mobile layouts, cloud accounts and
synchronization, live external-calendar connections, network AI providers, and a global
document library — all excluded per the approved design; none reappear indirectly.

## Reproduction guide (fresh checkout)

```
git clone <repo> && cd BEBOOSTED_REMASTER
dotnet restore BeBoosted.slnx
dotnet build BeBoosted.slnx -warnaserror
dotnet test BeBoosted.slnx
dotnet run --project src/BeBoosted.Desktop
dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -o publish/win-x64

# capture/update visual review screenshots (writes PNGs to the given directory):
BEBOOSTED_SCREENSHOT_DIR=<abs-dir> dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~ScreenshotCaptureTests"

# run against a disposable profile:
BEBOOSTED_DATA_DIR=<temp-dir> ./publish/win-x64/BeBoosted.exe
```

## Git history

1. `9229787` docs: define BeBoosted remaster design *(pre-existing)*
2. `a7af431` phase 1: establish Avalonia foundation
3. `9c37281` phase 2: implement task inbox
4. `a20e7ed` phase 3: implement calendar engine
5. `79d2487` phase 4: implement Priority Sort
6. `bf2c919` phase 5: implement plan drafts
7. `e7bc35d` phase 6: implement projects and files
8. `4e18e61` phase 7: implement AI architecture
9. `46a4a06` phase 8: package Windows build and document macOS readiness
10. docs: finalize implementation report *(the commit carrying this hash update)*

**Reality Loop.** Branch `feature/reality-loop`, cut from `13a3475` on
`feature/drive-linked-files` (the installed 1.1.0 build), final head
`411ca0c`. Merged locally in the plan's order on 2026-11-18,
`feature/drive-linked-files` into `main` first (it was unmerged; `62956fe`), then
`feature/reality-loop` (`2dcdd24`); then docs: record the merge commits *(the commit
carrying this hash update)*. `origin/main` is behind; pushing is a separate decision for
the owner.

**Project Workspaces.** Branch `feature/project-workspaces`, cut from `main` at `7c375bc`;
slice gates `20aa25c` (A), `2297ef1` (B), `634b198` (C), `7c2bff7` (D); Program close at
`a22e44d`. Not merged or pushed.

## Final acceptance checklist

| Requirement | Status |
|---|---|
| C# / .NET LTS / Avalonia 12 / MVVM / compiled bindings / SQLite / DI / logging / xUnit + headless | Implemented and verified |
| No Electron/React/WebView/HTTP server/global state/giant VM/mockup coordinates | Implemented and verified |
| Single cross-platform solution, platform behavior behind interfaces | Implemented and verified (Windows); macOS code-ready, not platform-verified |
| Core domain model (Task, Project, File, Resource, CalendarBlock, PlanningProposal, ComparisonDecision, PriorityRank, AIProvenance) | Implemented and verified |
| Design tokens, bundled OFL fonts, readable minimum type | Implemented and verified |
| Three primary destinations + Settings utility; drawer Inbox; temporary composer | Implemented and verified |
| First launch Today; last view restored | Implemented and verified |
| Timeline engine (ranges, scroll, Today/Week, now-line, overlaps, drag, resize, keyboard, completion, proposals, conflicts, 1440×960 & 1280×800) | Implemented and verified |
| Priority Sort (pairwise, real ties, period scoping, adaptive, undo, early exit, no fabricated scores, deterministic tests) | Implemented and verified |
| Plan drafts (lime-dash proposals, move/resize/remove/approve, Approve plan, Why evidence, undoable, fixed events never mutated) | Implemented and verified |
| Project Files (4 resource types, flat, preview, indexing states, citations, provenance links) | Implemented and verified |
| AI architecture (vendor-neutral port, deterministic provider, review-by-default, separate calendar permission, AI added labels) | Implemented and verified |
| Project-scoped retrieval with exact citations and Needs-review invalidation | Implemented and verified |
| Local-first persistence with migrations for all listed state | Implemented and verified |
| Accessibility (keyboard, focus, names, radio semantics, hit targets, states, non-color indicators) | Implemented and verified (headless + review; no screen-reader hardware pass) |
| Testing requirements incl. repository round trips, migrations, provenance invalidation, layout math, VM transitions, screenshots at both sizes | Implemented and verified |
| Windows packaging + clean-profile smoke test | Implemented and verified |
| macOS runtime verification | Blocked — requires a Mac (evidence: osx-arm64 publish succeeds; checklist above) |
| External calendars, network AI | Deferred by scope |
