# Reality Loop Program: calibration, coverage, Desk, live capture, rank provenance, margin questions, Horizon, and the four small holes

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking. Work one slice at a time, in order. Each slice ends at a green gate and a commit; do not start the next slice on a red gate.

**Date:** 2026-11-06

**Goal:** Close the plan-versus-reality loop and give sessions one focused surface, using data the app already records. Eight slices (A–H), each shippable alone. Slices A–D are the core and carry no design risk against the approved exclusions. Slices E–G touch the boundary (project ranks, model answers, a term horizon) and each begins with a one-page spec review before code.

**Architecture:** Every slice follows the house shape. Domain stays pure. New read models (calibration, coverage, hints, trails) are Application services over existing repositories. New persistence is additive SQL in `Persistence/Migrations/NNNN_*.sql`, forward-only, applied by `MigrationRunner`. Desktop view models extend `GuardedViewModelBase` when they mutate, report through `INoticeSink`, and end every mutation in exactly one `Reload()` + `DataChanged`. New overlays (Desk, Horizon) follow the `ActiveSort` / `IsInboxOpen` patterns in `ShellViewModel` and `MainWindow.axaml`. No new colors, fonts, radii, or shadows: everything renders from `Tokens.axaml` and `Typography.axaml`.

**Tech Stack:** C# / .NET 10, Avalonia 12 (headless xUnit for UI), CommunityToolkit.Mvvm partial observable properties, Microsoft.Data.Sqlite, xunit.v3.

**Reference frames:** `docs/design/mockups/reality-loop/` (14 approved mockups keyed by slice; the README there lists per-frame deviations from the app). Frames settle layout and hierarchy; copy stays with this plan's Copy tables.

**Spec authority:** `docs/superpowers/specs/2026-08-11-beboosted-remaster-design.md` (product definition and exclusions), the per-feature specs in `docs/superpowers/specs/`, and the "Design, in brief" section at the top of each slice below. Where this plan and an older spec disagree, this plan wins for the feature it introduces and the older spec wins for everything it does not touch.

## Global constraints

- `TreatWarningsAsErrors` is on solution-wide. `AvaloniaUseCompiledBindingsByDefault` is on: a binding to a missing member is a build error. Nullable is on; no `!` in new production code.
- **Foreign keys are enforced** (`SqliteConnectionFactory` sets `ForeignKeys = true`). Rely on `ON DELETE CASCADE`; walk children only when bytes or provenance must also go.
- Next free migration is **0015**. This plan assigns 0015–0020 in slice order. If another branch lands first, renumber and update this file in the same commit.
- Desktop references Infrastructure **only** in `App.axaml.cs`. Register new services in `Infrastructure/ServiceCollectionExtensions.cs` and resolve them in the composition root.
- Every new mutation on a view model goes through `TryMutate` / `TryMutateAsync` and reports into the injected `INoticeSink`. Editors keep their inline `Error`.
- Every successful mutation reloads and announces `DataChanged` exactly once. `TestShell.Create` in `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs` must be updated whenever a view-model constructor gains a dependency.
- Copy is verbatim from the Copy table inside each slice. `DomainException` messages pass to the user unchanged; `SqliteException` never does.
- Type floor 11px (`TextSizeMeta`); IBM Plex Mono (`FontMono`) for times, counts, ratios, and labels; Newsreader (`FontSerif`) only inside File reading surfaces.
- Tests are sentence-named xunit.v3 facts. SQLite tests use `TempDatabase`; Desktop tests use the in-memory doubles. Every error-path test is watched failing before it is trusted.
- Gates per slice: `dotnet format BeBoosted.slnx --verify-no-changes`, `dotnet build BeBoosted.slnx -warnaserror`, `dotnet test BeBoosted.slnx`, a disposable-profile launch (`BEBOOSTED_DATA_DIR=<temp>`) confirming the slice's migration applied, and screenshots at 1440×960 and 1280×800 (1100×720 for any new modal or overlay) into `docs/implementation/screenshots/<slice>/`.
- Close the running app before building (MSB3027 file lock).
- Baseline before Slice A: `BeBoosted.Tests` 756 passing, `BeBoosted.Desktop.Tests` 808 passing / 4 skipped, at `13a3475` on `feature/drive-linked-files`. Branch for this program: `feature/reality-loop`, cut from that commit.

## Slice map

| Slice | Delivers | Migration | Depends on |
|---|---|---|---|
| A | Outcome ledger, calibrated estimates in Why evidence, editor margin note, honest draft panel | 0015 | none |
| B | Coverage rule on Inbox and Daily rows, re-slot on Needs more time | none | A (ledger not required, but ordering) |
| C | Handoff notes, the Desk overlay, index-tab marker on blocks | 0016 | none |
| D | Composer live hints, visible Send, first-run placeholder | none | none |
| E | Rank provenance flyout; project-level sort and Week proportion bar | 0017 | spec review |
| F | Margin questions on the reading pane; local-folder linked File | 0018, 0019 | spec review; project 2 (content extraction) for model answers |
| G | Horizon drawer | none | B (coverage) |
| H | Repeating-occurrence exceptions, swap/push on drop, session ledger, Week compact card | 0020 | none |

---

# Slice A: Outcome ledger and calibrated estimates

## Design, in brief

Every `Done` and `Needs more time` outcome already tells the app how a session went against its plan; `TaskItem.RecordNeedsMoreTime` then overwrites the estimate and the evidence is gone. Slice A keeps it. A `session_outcomes` ledger row is written in the same transaction as the outcome, and the task keeps its first estimate in `original_estimate_minutes`. From the ledger, `CalibrationService` derives three descriptive facts, none of them a score:

1. **Realization ratio per project** (and overall): demanded minutes ÷ planned minutes over resolved sessions, floored at 1.0, where a Done session demanded its planned minutes and a Needs-more-time session demanded planned + remaining. It is an overrun factor: a Done session only says the planned time sufficed, never that it was too much. Shown only with ≥ 3 sessions in the sample. Didn't-happen sessions are excluded; they say nothing about duration.
2. **Task history**: planned versus demanded minutes across a task's resolved sessions.
3. **Realized minutes by weekday** over the trailing 8 weeks: Done session minutes (one-off outcomes plus completed repeating occurrences) per weekday, averaged over the weeks that had anything scheduled. The weekday figure covers the 56 days ending yesterday; the weekly figure covers the last 8 complete Monday–Sunday weeks. Today's sessions are in neither.

Three surfaces read them:

- **Scheduler.** `DeterministicScheduler.Plan` takes an optional calibration lookup. When a project's ratio is > 1.15, the planned minutes for that task become `round15(estimate × ratio)`, capped at 3× the estimate, and the Why DURATION line says so. At or below 1.15 the estimate is used as is. The planner only ever lengthens. The user's estimate on the task never changes.
- **Whole-task editor.** A margin note beside ESTIMATE, pencil gray, `TextSizeMeta`, mono: the task's own history when it has any, otherwise the project's ratio, otherwise nothing.
- **Plan draft panel.** One dashed-rule line under the lime total: what the user's weekdays or weeks have realized. Hidden under 3 weeks of data.

No new colors. The margin note is `BrushPencilGray` text on paper; the draft line is a `BrushRuleMedium` dashed rule above pencil-gray mono text.

## Copy

| Where | Text |
|---|---|
| Why DURATION, calibrated | `Planned {2 h} for a {1 h 30} estimate · your {Schoolwork} sessions run about {1.3}× estimate` |
| Why DURATION, overall ratio (no project) | `Planned {2 h} for a {1 h 30} estimate · your sessions run about {1.3}× estimate` |
| Editor margin, task history | `Past sessions of this task: {2 h 10} of {1 h 30} planned` |
| Editor margin, project ratio | `Your {Schoolwork} sessions run about {1.3}× estimate ({n} sessions)` |
| Editor margin, no project | `Your sessions run about {1.3}× estimate ({n} sessions)` |
| Editor margin, under sample | *(nothing rendered)* |
| Draft panel, Today | `Your {Thursdays} have realized about {4 h} of planned work (last 8 weeks).` |
| Draft panel, Week | `Your weeks have realized about {18 h} of {26 h} planned (last 8 weeks).` |
| Accessible name of the draft line | `Planning reality note` |

Ratios render with one decimal and a multiplication sign (`1.3×`). Durations use the existing `1 h 30` formatter, whose parts are joined with no-break spaces (U+00A0) so a wrapped line never breaks inside a duration.

### Task A1: Migration 0015 and the ledger repository

**Files:**
- Create: `src/BeBoosted.Infrastructure/Persistence/Migrations/0015_outcome_ledger.sql`
- Create: `src/BeBoosted.Domain/Calendar/SessionOutcomeRecord.cs`
- Create: `src/BeBoosted.Application/Calendar/ISessionOutcomeLedger.cs`
- Create: `src/BeBoosted.Infrastructure/Calendar/SqliteSessionOutcomeLedger.cs`
- Modify: `src/BeBoosted.Infrastructure/ServiceCollectionExtensions.cs`
- Test: `tests/BeBoosted.Tests/Persistence/Migration0015Tests.cs`, `tests/BeBoosted.Tests/Calendar/SqliteSessionOutcomeLedgerTests.cs`

**Migration:**

```sql
-- 0015: keep what each resolved session said about its plan. Written in the same
-- transaction as the outcome; cleared when the outcome is taken back. Didn't-happen
-- rows are kept for history but excluded from duration calibration.
CREATE TABLE session_outcomes (
    block_id TEXT NOT NULL REFERENCES calendar_blocks (id) ON DELETE CASCADE,
    occurrence_date TEXT NOT NULL,
    task_id TEXT NOT NULL REFERENCES tasks (id) ON DELETE CASCADE,
    project_id TEXT REFERENCES projects (id) ON DELETE SET NULL,
    outcome INTEGER NOT NULL,
    planned_minutes INTEGER NOT NULL,
    remaining_minutes INTEGER,
    recorded_at TEXT NOT NULL,
    PRIMARY KEY (block_id, occurrence_date)
) STRICT;

CREATE INDEX idx_session_outcomes_project ON session_outcomes (project_id);
CREATE INDEX idx_session_outcomes_task ON session_outcomes (task_id);
CREATE INDEX idx_session_outcomes_date ON session_outcomes (occurrence_date);

-- The estimate the user first gave, kept when Needs more time replaces the working one.
ALTER TABLE tasks ADD COLUMN original_estimate_minutes INTEGER;
UPDATE tasks SET original_estimate_minutes = estimated_minutes WHERE original_estimate_minutes IS NULL;
```

**Interfaces:**

```csharp
public sealed record SessionOutcomeRecord(
    CalendarBlockId BlockId, DateOnly OccurrenceDate, TaskId TaskId, ProjectId? ProjectId,
    BlockOutcome Outcome, int PlannedMinutes, int? RemainingMinutes, DateTimeOffset RecordedAt);

public interface ISessionOutcomeLedger
{
    void Upsert(SessionOutcomeRecord record);
    void Remove(CalendarBlockId blockId, DateOnly occurrenceDate);
    IReadOnlyList<SessionOutcomeRecord> GetForTask(TaskId taskId);
    IReadOnlyList<SessionOutcomeRecord> GetForProject(ProjectId? projectId); // null = tasks with no project
    IReadOnlyList<SessionOutcomeRecord> GetBetween(DateOnly from, DateOnly to);
}
```

- [x] **Step 1: Failing migration test.** Seed a `TempDatabase` at version 14 with two tasks (one with `estimated_minutes = 90`, one null); apply; assert version 15, `original_estimate_minutes` is 90 and NULL respectively, `session_outcomes` exists and is empty. Run → FAIL (no file).
- [x] **Step 2: Failing repository tests.** Round-trip every column; `Upsert` twice on the same key replaces; `Remove` deletes exactly one; `GetForProject(null)` returns only null-project rows; deleting the block cascades the row; deleting the task cascades the row.
- [x] **Step 3: Implement** the SQL, the record, the port, and the repository (shared-connection constructor pattern from `SqliteCalendarBlockRepository`, so Task A3 can bind it to the mutation transaction). Register in DI.
- [x] **Step 4:** Run both test classes → PASS. Full suite → green. Commit: `feat: migration 0015 session outcome ledger`.

### Task A2: `TaskItem.OriginalEstimate`

**Files:**
- Modify: `src/BeBoosted.Domain/Tasks/TaskItem.cs`, `src/BeBoosted.Infrastructure/Tasks/SqliteTaskRepository.cs`
- Test: `tests/BeBoosted.Tests/Domain/TaskItemTests.cs`, `tests/BeBoosted.Tests/Tasks/SqliteTaskRepositoryTests.cs`

**Interfaces:** `public TimeSpan? OriginalEstimate { get; private set; }`. Set by `Create` from the initial estimate; set by `SetEstimatedDuration` only while `OriginalEstimate` is null; **never** changed by `RecordNeedsMoreTime`. `Rehydrate` gains the parameter with no default (house rule from `Resource.Rehydrate`).

- [x] **Step 1: Failing tests.** `RecordNeedsMoreTime` replaces `EstimatedDuration` and leaves `OriginalEstimate` untouched; a task created without an estimate takes its first `SetEstimatedDuration` as original and keeps it on the second; repository round-trips the column; a legacy row (NULL original, non-null estimate) rehydrates with original = estimate (the migration backfill makes this true; the test pins it).
- [x] **Step 2: Implement.** Update all `Rehydrate` call sites (repository, test doubles).
- [x] **Step 3:** Suite green. Commit: `feat: tasks keep their original estimate`.

### Task A3: Ledger writes inside `RecordOutcome`, `ClearSessionOutcome`, and occurrence completion

**Files:**
- Modify: `src/BeBoosted.Application/Calendar/ICalendarMutations.cs`, `src/BeBoosted.Infrastructure/Persistence/SqliteCalendarMutations.cs`, `src/BeBoosted.Application/Calendar/CalendarService.cs`
- Modify: `tests/BeBoosted.Tests/Support/*` in-memory `ICalendarMutations` double
- Test: `tests/BeBoosted.Tests/Calendar/CalendarServiceLedgerTests.cs`, extend `CalendarMutationAtomicityTests`

**Interfaces:** `ICalendarMutations` gains a five-repository overload:

```csharp
void Execute(Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
    IPlanningProposalRepository, ISessionOutcomeLedger> mutation);
```

The existing three- and four-argument overloads become default interface methods delegating to it. `SqliteCalendarMutations` binds `SqliteSessionOutcomeLedger` to the same connection and transaction.

Behavior:
- `RecordOutcome(id, Done | NeedsMoreTime | DidntHappen, remaining)` upserts a ledger row with `planned_minutes = block.Duration`, `remaining_minutes = remaining` for Needs more time, `project_id = task.ProjectId`, `occurrence_date = block.Date`, in the same `Execute`.
- `ClearSessionOutcome` removes the row in the same `Execute`.
- `CompleteOccurrence(id, date)` upserts a `Done` row for a repeating block (planned = block duration, occurrence_date = date); `ReopenOccurrence` removes it. `SetOccurrenceCompletion` follows.
- `CompleteTask` (aggregate) upserts `Done` rows only for the one-off sessions it resolves that have already ended (date + end time ≤ now); a future session is still resolved Done on the block but gets no ledger row. `ReopenTask` removes whatever rows exist. Same transaction.
- Moving a resolved one-off session (`MoveBlock`, `RescheduleSession`, `UpdateSessionSchedule`) re-keys its ledger row to the block's new date in the same `Execute` as the move. `planned_minutes` freezes at the moment the outcome is recorded: a later resize or reschedule never rewrites it. Clearing the outcome and recording it again is how the ledger takes a corrected duration.

- [x] **Step 1: Failing tests.** One per bullet above, on real SQLite. Plus atomicity: inject a ledger double that throws on `Upsert`; assert the block's outcome did **not** persist (extend the existing failure-injection pattern in `CalendarMutationAtomicityTests`).
- [x] **Step 2: Implement.** Keep validation-before-mutation.
- [x] **Step 3:** Suite green. Commit: `feat: session outcomes write the ledger atomically`.

### Task A4: `CalibrationService`

**Files:**
- Create: `src/BeBoosted.Application/Calendar/CalibrationService.cs`
- Test: `tests/BeBoosted.Tests/Calendar/CalibrationServiceTests.cs`

**Interfaces:**

```csharp
public sealed record Calibration(double Ratio, int SampleSize);
public sealed record TaskHistory(int PlannedMinutes, int DemandedMinutes, int Sessions);
public sealed record WeekdayRealization(DayOfWeek Day, int AveragePlannedMinutes, int AverageRealizedMinutes, int WeeksSampled);

public sealed class CalibrationService(ISessionOutcomeLedger ledger, ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions, IClock clock)
{
    public const int MinimumSample = 3;
    public const int TrailingWeeks = 8;
    public const int MinimumWeeks = 3;

    public Calibration? ForProject(ProjectId? projectId);         // null below MinimumSample
    public Calibration? Overall();
    public TaskHistory? ForTask(TaskId taskId);                     // null with no resolved sessions
    public IReadOnlyDictionary<ProjectId?, double> RatioLookup();   // only projects with a calibration
    public WeekdayRealization? ForWeekday(DayOfWeek day);           // null under MinimumWeeks
    public (int PlannedMinutes, int RealizedMinutes, int Weeks)? ForWeeks(); // trailing TrailingWeeks, null under MinimumWeeks
}
```

Rules: demanded = planned (Done) or planned + remaining (Needs more time); Didn't happen excluded from ratio and history; ratio = Σdemanded ÷ Σplanned, floored at 1.0. Realized minutes by weekday count Done ledger rows plus completed repeating occurrences (`GetBetween` on completions joined to block duration, de-duplicated by block and date); planned minutes count every occurrence scheduled on that weekday in the window. Averages divide by weeks that had at least one scheduled occurrence on that weekday.

Windows (named constants in `CalibrationService`): `ForWeekday` covers the `TrailingWeeks × 7` = 56 days ending yesterday; `ForWeeks` covers the last `TrailingWeeks` = 8 complete Monday–Sunday weeks, the current week excluded, and returns per-week averages. Today's sessions are in neither. A one-off session that is Done on its block but has no ledger row (completed ahead of time by whole-task completion) counts on neither side. Sessions resolved Done before the ledger existed get their rows from migration 0015's backfill (Task A7).

- [x] **Step 1: Failing tests.** Two Done + one Needs-more-time (60 planned, 30 remaining) → ratio 1.17, sample 3; two rows → null; Didn't-happen rows ignored; `ForTask` sums planned and demanded; `ForWeekday` averages only weeks with something scheduled and returns null under 3 weeks; `RatioLookup` omits under-sample projects; null-project bucket works.
- [x] **Step 2: Implement.** Pure LINQ over repository reads. Register in DI.
- [x] **Step 3:** Suite green. Commit: `feat: calibration read model over the outcome ledger`.

### Task A5: Calibrated planning in the scheduler and Why evidence

**Files:**
- Modify: `src/BeBoosted.Domain/Planning/DeterministicScheduler.cs`, `src/BeBoosted.Application/Planning/PlanningService.cs`
- Test: `tests/BeBoosted.Tests/Planning/DeterministicSchedulerTests.cs`, `tests/BeBoosted.Tests/Planning/PlanningServiceTests.cs`

**Interfaces:** `DeterministicScheduler.Plan` gains a trailing optional `IReadOnlyDictionary<ProjectId?, double>? calibration = null` and a `Func<TaskId, string?>? projectNameFor = null` (for the Why text). Planned minutes for a task = `estimate` unless the task's project (or the null bucket) has a ratio > 1.15 (one-sided, exclusive: exactly 1.15 does not calibrate), in which case `Round15(estimate × ratio)` capped at `3 × estimate` and floored at `MinSession`. Calibration never plans less than the estimate: when the calibrated result is less than or equal to the uncalibrated plan (rounding absorbed the adjustment, or rounded below it), the task is planned as if uncalibrated and the Why line is the plain one. The Why `Duration` string follows the Copy table. `PlanningService.CreateDraft` passes `calibration.RatioLookup()` and a project-name resolver.

- [x] **Step 1: Failing tests.** Ratio 1.3 on a 90-minute task plans 120 (1.3 × 90 = 117 → 120) and the Why line reads exactly `Planned 2 h for a 1 h 30 estimate · your Schoolwork sessions run about 1.3× estimate`; ratio 1.1 plans 90 with the unchanged Why line; ratio 4.0 caps at 270; a task in a project without calibration uses the null bucket only when it has no project; determinism holds with calibration present; `PlanningService.CreateDraft` on real SQLite with three ledger rows produces the calibrated block.
- [x] **Step 2: Implement.**
- [x] **Step 3:** Suite green. Commit: `feat: the planner sizes sessions by realized outcomes and says so`.

*Correction (2026-11-12, owner ruling):* the plain (uncalibrated) Why DURATION line also uses the shared duration formatter: `1 h 30`, and `2 sessions · 2 h total` (`5b3e019`).

### Task A6: Editor margin note and draft reality line

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/WholeTaskEditorViewModel.cs`, `src/BeBoosted.Desktop/Views/WholeTaskEditorView.axaml`
- Modify: `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs` (new ctor dep `CalibrationService`; `DraftRealityNote`, `HasDraftRealityNote`), `src/BeBoosted.Desktop/Views/CalendarView.axaml` (draft panel), `src/BeBoosted.Desktop/Views/DailyTaskListView.axaml` (Today draft banner)
- Modify: `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs` (`TestShell.Create`)
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/WholeTaskEditorViewModelTests.cs`, `PlanDraftViewModelTests.cs`, `tests/BeBoosted.Desktop.Tests/Ui/CalibrationRenderTests.cs`

**Interfaces:** `WholeTaskEditorViewModel.EstimateMarginNote : string?` and `HasEstimateMarginNote`; resolved at open from `CalibrationService.ForTask` then `ForProject`. `CalendarViewModel.DraftRealityNote` recomputed in `CreateDraft` and on `VisibleDate` change while a draft is active: Today → `ForWeekday(VisibleDate.DayOfWeek)`, Week → `ForWeeks()`.

View: the margin note sits in the editor's ESTIMATE row as a second line, `Classes="meta mono"`, `Foreground={StaticResource BrushPencilGray}`, `TextWrapping="Wrap"`. The draft line sits under the summary totals: a 1px `BrushRuleMedium` dashed `Border` (use `BorderDashArray` or a `Line` with `StrokeDashArray="3,3"`), then the sentence in `meta mono` pencil gray. `AutomationProperties.Name="Planning reality note"`.

- [x] **Step 1: Failing VM tests.** Editor shows the task-history sentence when history exists, the project sentence when only the project has calibration, nothing otherwise; draft note appears for Today with ≥ 3 weeks and is absent under; switching VisibleDate while a draft is open recomputes the weekday.
- [x] **Step 2: Failing render test.** Headless: seed 4 weeks of outcomes, open the editor and the draft, assert the two `TextBlock`s render with the exact copy. Capture `editor-margin-note-*` and `plan-draft-reality-*` at 1440×960 and 1280×800.
- [x] **Step 3: Implement.** Update `TestShell.Create`.
- [x] **Step 4:** Gates. Disposable-profile launch applies 15. Commit: `feat: estimate margin note and the draft reality line`.

### Task A7: Backfill the ledger from sessions resolved before it existed; unbreakable durations

Added 2026-11-10 by owner ruling. Migration 0015 is on an unmerged branch and no live profile has run it, so the migration is amended rather than followed by a new one.

**Files:**
- Modify: `src/BeBoosted.Infrastructure/Persistence/Migrations/0015_outcome_ledger.sql`
- Modify: `src/BeBoosted.Domain/Planning/DurationText.cs`
- Test: `tests/BeBoosted.Tests/Persistence/Migration0015Tests.cs`, `tests/BeBoosted.Tests/Domain/DurationTextTests.cs`

**Backfill:** after the `CREATE TABLE`, insert one `session_outcomes` row per `calendar_blocks` row that is Done, has a task, is not repeating, and has already ended in local time (date + end time ≤ now). `planned_minutes` comes from the block's start and end times, `project_id` from the task, `remaining_minutes` is NULL, `recorded_at` is the block's outcome timestamp, `occurrence_date` is the block's date. Needs-more-time blocks are skipped (the remaining time is unknown) and Didn't-happen blocks are skipped (excluded from everything). A Done block in the future gets no row, matching whole-task completion.

**Durations:** the single formatter joins its parts with U+00A0 (`1 h 30`, `45 min`, `2 h`).

- [x] **Step 1: Failing migration test.** A database seeded at version 14 with two Done blocks (one elapsed, one future) and one Needs-more-time block yields exactly one ledger row after migrating, with the elapsed block's date, planned minutes, task, project, and outcome timestamp.
- [x] **Step 2: Failing formatter assertion.** The formatter's output contains no ordinary space.
- [x] **Step 3: Implement.** Suite green. Commits: `feat: migration 0015 backfills past Done sessions into the ledger`, `fix: durations never wrap mid-value`.

### Slice A gate

- [x] `format --verify-no-changes`, `build -warnaserror`, full test run, disposable-profile launch (migration 15 logged), screenshots reviewed. Record results in `docs/superpowers/plans/2026-11-06-reality-loop-program-verification.md` under "Slice A".

---

# Slice B: Coverage and re-slot on drift

## Design, in brief

**Coverage** answers "is enough time on the calendar before this is due?" without storing an urgency. Coverage measures **remaining work**, for an open task with a deadline and an estimate:

- `remaining` = the task's estimate − Σ Done minutes recorded after the most recent Needs-more-time outcome (all Done minutes when there is none). Done sessions recorded before a Needs more time are ignored: the user already folded them in when they said what was left. Completed repeating occurrences count as Done minutes. Didn't-happen sessions count as neither Done nor pending.
- `pending` = pending one-off sessions dated on or before the deadline plus future repeating occurrences through the deadline.
- The task is covered when `pending ≥ remaining`. When `remaining ≤ 0` it is covered even with nothing pending: the work is done and the task just hasn't been ticked.

Coverage reads `CalendarBlock.Outcome` and `OutcomeRecordedAt` from the task's sessions and the occurrence-completion records. It never reads the outcome ledger, so Slice B is independent of Slice A's tables.

It renders as a 2px rule under the row: a graphite segment for the pending share of the remaining work, a hatched segment for the shortfall, and a mono label `{pending} of {remaining} before Fri` (`2 h of 5 h before Fri`). Covered rows draw a plain full graphite rule and no label; rows without a deadline or estimate draw nothing. Underfunded means not covered and the deadline is within 14 days: those rows get the label; others stay quiet.

Coverage never reorders ranked tasks (ranks are the user's). It only breaks ties among **unranked** tasks in the scheduler that share a deadline: larger shortfall first. Deadline stays ahead of shortfall, because the scheduler plans unscheduled tasks, whose shortfall is simply their remaining estimate; shortfall first would plan a large task due in three weeks before a small one due tomorrow.

**Re-slot on drift.** Recording Needs more time with 40 minutes left currently returns the task to the Inbox and stops. Slice B proposes the remainder immediately: a one-task draft placed in the nearest open slot from now through the end of the current week, rendered as the usual lime-wash dashed proposal (Today row of kind `Proposal` with session label `Re-slot · 40 min left`), approvable or discardable like any draft. Because the app allows one active draft, the re-slot is skipped when a draft is already open and a plain notice says so. The re-slot stands in for the task's return to the Inbox, so a task that still has another pending session is not re-slotted and gets no notice (that session is the answer; coverage shows whether it is enough).

## Copy

| Where | Text |
|---|---|
| Coverage label | `{2 h} of {5 h} before {Fri}` (deadline as the existing relative-day formatter) |
| Coverage accessible name | `{2 hours} of {5 hours} scheduled before {Friday}` |
| Re-slot session label | `Re-slot · {40 min} left` |
| Re-slot skipped (draft open) | `A plan draft is open, so the remaining {40 min} stays in your Inbox.` |
| Re-slot found nothing | `No open time this week for the remaining {40 min}; it stays in your Inbox.` |
| Why SOURCE for a re-slot block | `Needs more time on {Wed} · {40 min} left` |

### Task B1: `CoverageService`

**Files:**
- Create: `src/BeBoosted.Domain/Calendar/Coverage.cs` (the record lives in Domain because Task B3 hands it to the Domain scheduler)
- Create: `src/BeBoosted.Application/Calendar/CoverageService.cs`
- Test: `tests/BeBoosted.Tests/Calendar/CoverageServiceTests.cs`

**Interfaces:**

```csharp
// Domain
public sealed record Coverage(int PendingMinutes, int RemainingMinutes, DateOnly Deadline)
{
    public double Fraction => RemainingMinutes <= 0 ? 1 : Math.Min(1, (double)PendingMinutes / RemainingMinutes);
    public bool IsCovered => PendingMinutes >= RemainingMinutes;   // true whenever RemainingMinutes <= 0
    public int ShortfallMinutes => Math.Max(0, RemainingMinutes - PendingMinutes);
}

// Application
public sealed class CoverageService(ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions, IClock clock)
{
    public const int UnderfundedHorizonDays = 14;
    public Coverage? For(TaskItem task);                       // null without deadline or estimate
    public bool IsUnderfunded(TaskItem task);                   // not covered && deadline − today ≤ 14
    public IReadOnlyDictionary<TaskId, Coverage> ForAll(IReadOnlyList<TaskItem> tasks);
}
```

- [x] **Step 1: Failing tests.** Two pending one-offs before the deadline count as pending; a session after the deadline does not; a Done session is subtracted from remaining and is not pending; a Done session recorded before a Needs more time is ignored and one recorded after it is subtracted; a Didn't-happen session counts as neither; future repeating occurrences through the deadline count once each as pending and completed occurrences count as Done minutes; a task with all its work done and nothing pending is covered; `remaining ≤ 0` is covered and not underfunded (no label); no deadline → null; `IsUnderfunded` false at 15 days out and true at 14.
- [x] **Step 2: Implement.** Register in DI.
- [x] **Step 3:** Commit: `feat: coverage read model`.

### Task B2: Coverage on Inbox and Daily rows

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/TaskRowViewModel.cs`, `DailyRowViewModel.cs`, `InboxViewModel.cs`, `DailyListViewModel.cs`
- Modify: `src/BeBoosted.Desktop/Views/InboxDrawerView.axaml`, `DailyTaskListView.axaml`
- Modify: `src/BeBoosted.Desktop/Styles/Tokens.axaml` (one `DrawingBrush` named `BrushHatchGraphite` built from `ColorGraphite40` on transparent; it is a pattern, not a new color)
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/CoverageRowTests.cs`, `tests/BeBoosted.Desktop.Tests/Ui/CoverageRenderTests.cs`

**Interfaces:** on both row VMs: `Coverage? Coverage`, `bool ShowCoverageRule`, `bool ShowCoverageLabel` (underfunded only), `double CoverageFraction`, `string CoverageText`, `string CoverageAccessibleText`. The list VMs compute `ForAll` once per rebuild and hand each row its value.

View: under the row content, a `Grid` with `ColumnDefinitions="{Fraction}*,{1−Fraction}*"` is awkward in compiled bindings; instead a `Panel` of height 2 with two `Border`s whose widths bind through a tiny `CoverageWidthConverter` taking the parent width. Left border `BrushGraphite`, right border `BrushHatchGraphite`. Label `meta mono` pencil gray to the right of the row's existing meta.

- [x] **Step 1: Failing VM tests.** Row exposes the label only when underfunded; covered task shows the rule and no label; a task without a deadline shows neither.
- [x] **Step 2: Failing render test.** Underfunded row renders both borders and the label text; covered row renders one. Capture `inbox-coverage-*`, `daily-coverage-*`.
- [x] **Step 3: Implement.**
- [x] **Step 4:** Commit: `feat: coverage rule and label on task rows`.

*Correction (2026-11-12, owner ruling):* inside the coverage label the day reads `today` / `tomorrow` in lower case (`0 min of 45 min before today`), and an overdue task shows no coverage rule at all. The fully hatched rule on an unscheduled task due within 14 days stays (`d6e0559`).

### Task B3: Unranked tie-break by shortfall

**Files:**
- Modify: `src/BeBoosted.Domain/Planning/DeterministicScheduler.cs`, `src/BeBoosted.Application/Planning/PlanningService.cs`
- Test: `tests/BeBoosted.Tests/Planning/DeterministicSchedulerTests.cs`

**Interfaces:** `Plan` gains optional `IReadOnlyDictionary<TaskId, Coverage>? coverage`. Ordering becomes: rank → deadline → (unranked only) larger shortfall minutes first → created. Ranked tasks are never reordered by coverage, including tasks that share a rank.

- [x] **Step 1: Failing tests.** Two unranked tasks with equal deadlines order by shortfall; a ranked task stays ahead of an unranked one with a larger shortfall.
- [x] **Step 2: Implement.** Commit: `feat: coverage breaks ties among unranked tasks`.

### Task B4: Re-slot on Needs more time

**Files:**
- Modify: `src/BeBoosted.Application/Planning/PlanningService.cs` (`CreateRemainderDraft`)
- Modify: `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs` (`RecordOutcome` path), `DailyListViewModel.cs`, `CalendarBlockViewModel.cs`
- Test: `tests/BeBoosted.Tests/Planning/PlanningServiceTests.cs`, `tests/BeBoosted.Desktop.Tests/ViewModels/ReslotTests.cs`

**Interfaces:**

```csharp
public enum RemainderDraftStatus { Created, DraftAlreadyOpen, NoOpenTime }
public sealed record RemainderDraftResult(RemainderDraftStatus Status, PlanningProposal? Proposal, TimeSpan Remaining);
public RemainderDraftResult CreateRemainderDraft(TaskId taskId, TimeSpan remaining, DateOnly recordedOn);
```

Behavior: if `GetActiveDraft()` is a live draft → `DraftAlreadyOpen`, nothing written. Else run `DeterministicScheduler.Plan` with the single task, `periodStart = today`, `periodEnd = end of the current Monday-start week`, `now` honored, the task's estimate temporarily taken as `remaining` for the plan call (the persisted task already holds `remaining` after `RecordNeedsMoreTime`, so no override is needed; assert this). Session label `Re-slot · {remaining} left`; Why `Source` per Copy. Empty result → `NoOpenTime`. The desktop calls it right after a successful Needs-more-time `RecordOutcome`, inside the same `TryMutate`, and reports the two non-created statuses through the notice sink.

- [x] **Step 1: Failing service tests.** Created with the label and source; `DraftAlreadyOpen` leaves the open draft untouched; `NoOpenTime` when the week is full; the remainder, not the original estimate, sizes the block.
- [x] **Step 2: Failing VM tests.** Recording Needs more time on a Daily row yields a Proposal row with the re-slot label on the same day when open time exists; with a draft open the notice sink receives the exact skipped sentence and no second draft exists.
- [x] **Step 3: Implement.**
- [x] **Step 4:** Gates, screenshots `daily-reslot-*`. Commit: `feat: Needs more time proposes the remainder in place`.

*Correction (2026-11-12, owner ruling):* the two "stays in your Inbox" sentences show in the Calendar's neutral toast (`ShowNotice`), not through `INoticeSink`. An informational sentence in the failure accent reads as an error (`d6e0559`).

### Slice B gate

- [x] Same gate as A; record under "Slice B".

---

# Slice C: Handoff notes and the Desk

## Design, in brief

A **handoff note** is one line written when a session is resolved ("stopped at §2.3, the proof needs the lemma"). The next session of the same task shows it first. Notes attach to a (block, occurrence date) pair so repeating occurrences carry their own. Blocks and rows whose task has a note waiting for them get the Files' index-tab treatment: a small labeled tab on the top edge reading `NOTE`. This is the only place the folio tab appears outside Projects, and it carries one meaning.

The **Desk** is a focused overlay for one session, the second of its kind after Priority Sort. It shows: a scope line (`DESK · Thu, Nov 6 · 9:00–10:30`), the session title with the parent task beneath, the project chip, the previous handoff note in a quiet quoted block with `FROM {Tue, Nov 4}`, a Materials shelf (the task's project Files as folios; resources cited by the task's provenance listed first with a lime-wash `cited` chip), and a bottom bar with the same checkbox + secondary outcome control the rows use, plus the `Where I stopped` field. Clicking a folio opens that File's reading surface in the right half of the Desk (the existing `FileDetailViewModel` and its view, unchanged). Escape closes the Desk and returns focus to the block or row that opened it. No timer. The current time is the existing lime "now" dot drawn on a small ruled strip of the session's hour range, so the user can see where in the slot they are without a countdown.

## Copy

| Where | Text |
|---|---|
| Note field placeholder | `Where I stopped (optional)` |
| Note tab label | `NOTE` |
| Previous note header | `FROM {Tue, Nov 4}` |
| Desk scope line | `DESK · {Thu, Nov 6} · {9:00–10:30 AM}` |
| Materials heading | `MATERIALS` |
| Cited chip | `cited` |
| Empty materials | `No Files in {Project} yet.` / `This task has no project, so there are no materials to show.` |
| Open Desk action name | `Open desk for {title}` |
| Desk accessible name | `Desk — {title}` |

### Task C1: Migration 0016 and `ISessionNoteRepository`

**Files:**
- Create: `src/BeBoosted.Infrastructure/Persistence/Migrations/0016_session_notes.sql`
- Create: `src/BeBoosted.Domain/Calendar/SessionNote.cs`, `src/BeBoosted.Application/Calendar/ISessionNoteRepository.cs`, `src/BeBoosted.Infrastructure/Calendar/SqliteSessionNoteRepository.cs`
- Test: migration test, repository round-trip, cascade on block delete

```sql
CREATE TABLE session_notes (
    block_id TEXT NOT NULL REFERENCES calendar_blocks (id) ON DELETE CASCADE,
    occurrence_date TEXT NOT NULL,
    note TEXT NOT NULL,
    written_at TEXT NOT NULL,
    PRIMARY KEY (block_id, occurrence_date)
) STRICT;
```

`SessionNote(CalendarBlockId BlockId, DateOnly OccurrenceDate, string Note, DateTimeOffset WrittenAt)`; `Note` trimmed, max 280 characters (domain validation: `DomainException("A handoff note is one line — keep it under 280 characters.")`).

- [x] Steps as A1. Commit: `feat: migration 0016 session notes`.

### Task C2: Notes in `CalendarService`

**Files:**
- Modify: `src/BeBoosted.Application/Calendar/CalendarService.cs`, `ICalendarMutations.cs` (+ `ISessionNoteRepository` in the five-way overload becomes six-way; keep defaults), `SqliteCalendarMutations.cs`
- Test: `tests/BeBoosted.Tests/Calendar/CalendarServiceNotesTests.cs`

**Interfaces:**

```csharp
public void RecordOutcome(CalendarBlockId id, BlockOutcome outcome, TimeSpan? remaining = null, string? handoffNote = null);
public bool SetOccurrenceCompletion(CalendarBlockId id, DateOnly occurrenceDate, bool completed, string? handoffNote = null);
public SessionNote? GetHandoffFor(CalendarBlockId blockId, DateOnly occurrenceDate);
    // the most recent note from an earlier resolved session/occurrence of the same task
public IReadOnlySet<TaskId> GetTaskIdsWithHandoff(DateOnly from, DateOnly to);
    // tasks whose next pending session in the range has a note waiting
```

A blank note writes nothing. A note is written in the same transaction as the outcome.

- [x] **Step 1: Failing tests.** Note persists with Done; blank note writes no row; `GetHandoffFor` returns the latest earlier note and ignores later sessions; repeating occurrences carry independent notes; deleting the block cascades.
- [x] **Step 2: Implement.** Commit: `feat: handoff notes travel with outcomes`.

### Task C3: Note field on the outcome controls and the index-tab marker

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/DailyRowViewModel.cs`, `CalendarBlockViewModel.cs`, `DailyListViewModel.cs`, `CalendarViewModel.cs`
- Modify: `src/BeBoosted.Desktop/Views/DailyTaskListView.axaml`, `CalendarBlockView.axaml`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/HandoffRowTests.cs`, `tests/BeBoosted.Desktop.Tests/Ui/HandoffRenderTests.cs`

**Interfaces:** row VMs gain `[ObservableProperty] string HandoffDraft`, `bool HasHandoffWaiting`, `string? HandoffText`, `string? HandoffFromText`. The secondary outcome flyout (both surfaces) gets the note `TextBox` above its buttons; the checkbox path passes `HandoffDraft` too (a user can type the note, then tick). `HasHandoffWaiting` renders the tab: a `Border` 18px tall at the top edge, `BrushFolioUnderlay` fill, `BrushBorderDefault` stroke, `RadiusSmall` top corners, mono `NOTE` at `TextSizeMeta` (reuse the folio tab classes from `ProjectsView.axaml`; extract them to `Controls.axaml` as `Border.indexTab` / `TextBlock.indexTabLabel` if not already shared).

**Layout decision (from mockup `C2`):** the tab sits **inside** the block's top edge, inset 8px from the left and overlapping the block's own border, never above it. Adjacent timeline blocks touch, so a tab that extends upward collides with the previous block. On Daily rows the tab sits at the row's top-left inside the row bounds for the same reason. Reference: `docs/design/mockups/reality-loop/C2-week-note-tab-outcome-flyout.png` (the frame draws it above; the inset is the correction).

- [x] **Step 1: Failing VM tests.** Ticking with a draft note persists it; the next session's row has `HasHandoffWaiting` and the exact `FROM` text; the Week block VM mirrors it.
- [x] **Step 2: Failing render test.** A block with a waiting note renders the `NOTE` tab; one without does not.
- [x] **Step 3: Implement.** Commit: `feat: Where I stopped, and the NOTE tab`.

### Task C4: `DeskViewModel` and `DeskView`

**Files:**
- Create: `src/BeBoosted.Desktop/ViewModels/DeskViewModel.cs`, `src/BeBoosted.Desktop/Views/DeskView.axaml(.cs)`
- Modify: `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs` (`ActiveDesk`, `IsDeskActive`, `OpenDesk(CalendarBlockId, DateOnly)`, `CloseDesk()`, Escape layering: Desk closes before the Inbox drawer and after any editor), `MainWindow.axaml` (a `Panel` sibling of the sort overlay bound to `IsDeskActive`), `MainWindow.axaml.cs` (focus capture/restore, `D` key on a focused block/row)
- Modify: `DailyRowViewModel.cs` / `DailyTaskListView.axaml` (quiet action "Open desk"), `CalendarBlockView.axaml` (flyout item)
- Modify: `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/DeskViewModelTests.cs`, `tests/BeBoosted.Desktop.Tests/Ui/DeskUiTests.cs`

**Interfaces:**

```csharp
public sealed partial class DeskViewModel : GuardedViewModelBase
{
    public string ScopeLine { get; }            // "DESK · Thu, Nov 6 · 9:00–10:30 AM"
    public string Title { get; }                // session title or task title
    public string? ParentTitle { get; }
    public string? ProjectName { get; }
    public SessionNote? PreviousNote { get; }   // + HasPreviousNote, PreviousNoteFromText
    public ObservableCollection<FolioCardViewModel> Materials { get; }
    public ObservableCollection<ResourceRowViewModel> Cited { get; }
    public string? MaterialsEmptyText { get; }
    [ObservableProperty] public partial FileDetailViewModel? OpenFile { get; private set; }
    public double NowFraction { get; }          // 0..1 within the session's range, clamped; refreshed by the calendar's 60s tick
    public bool IsDone { get; }                 // mirrors the row's completion state
    [ObservableProperty] public partial string HandoffDraft { get; set; }
    [RelayCommand] void ToggleDone(); [RelayCommand] void RecordNeedsMoreTime(int minutes);
    [RelayCommand] void RecordDidntHappen(); [RelayCommand] void OpenMaterial(FolioCardViewModel card);
    [RelayCommand] void Close();
}
```

Layout: `DockPanel`. Top: scope line (mono, pencil gray), title (`TextSizeDisplay`), parent and project line. Left column (min 380px): previous note block (paper card, `BrushRuleLight` left rule, serif is **not** used here; UI font), MATERIALS heading and the folio shelf (reuse the Projects folio template). Right column: `ContentControl` for `OpenFile` with the existing File DataTemplate; empty state is a plain paper surface with no text. Bottom bar: a 2px ruled strip spanning the session range with the lime now-dot at `NowFraction`, then the checkbox, the secondary outcome button, the note `TextBox`. Width: full window minus the rail; background `BrushWorkbenchCream`; the two columns are `BrushPaperWhite` cards with `ShadowPanel`. Minimum 1100×720 without horizontal scroll.

*Correction (2026-11-11, user's ruling):* the code has no reusable File view or folio template (both are inline in `ProjectsView.axaml`, and `FileDetailViewModel`/`FolioCardViewModel` act on the Projects section). The Desk's right column is therefore a reading-only `DeskFileViewModel` (title in the serif, resources flat, note text in the serif, `Open`, `Open in Projects`; no editing, no sync), `Materials`/`Cited` are Desk-owned card view models in the folio's look, and `Button.folio` moved unchanged into `Styles/Controls.axaml`. Added copy: `Open in Projects`, `Open`, `No resources in this File yet.`

- [x] **Step 1: Failing VM tests.** Opening from a block populates scope, titles, previous note, materials (project Files), and cited resources first; toggling Done with a draft note records both and closes nothing (the Desk stays until Escape); `OpenMaterial` sets `OpenFile`; a task without a project shows the no-project sentence.
- [x] **Step 2: Failing UI tests.** Escape closes the Desk and restores focus to the invoking row; `D` on a focused Daily session row opens it; Tab wraps within the overlay; render at 1100×720 has no horizontal scroll; capture `desk-*` at three sizes.
- [x] **Step 3: Implement.**
- [x] **Step 4:** Gates. Commit: `feat: the Desk`.

### Slice C gate

- [x] As before; disposable-profile launch logs migration 16. Record under "Slice C".

---

# Slice D: Composer live hints and a visible Send

## Design, in brief

While the user types, the heuristic's own parsers run on the text and show what they see as lime-wash chips under the field: `Fri`, `2 h`, `DECA`. Each chip has an `×`; dismissing one tells the capture to drop that attribute from the drafts it produces. Chips are a preview of the built-in parser; when the capture model is Claude or Ollama the chips still come from the heuristic and the row reads `preview` in mono, because the model's result may differ and the review list remains the authority. The composer gains a visible **Send** button (lime, with the return glyph) in both the collapsed strip and the expanded panel, and a first-run placeholder that demonstrates the input shape.

## Copy

| Where | Text |
|---|---|
| First-run placeholder (until the first capture is sent) | `Type what you need to do, e.g. “Finish the DECA deck before Friday, about 2 hours”` |
| Standing placeholder | *(unchanged `DefaultPlaceholder`)* |
| Send button | `Send` with the `↵` glyph; accessible name `Send message` |
| Preview tag (model configured) | `preview` |
| Chip accessible names | `Deadline {Friday}, remove`, `Estimate {2 hours}, remove`, `Project {DECA}, remove` |

### Task D1: `CapturePhraseParser` in Application

**Files:**
- Create: `src/BeBoosted.Application/Ai/CapturePhraseParser.cs`
- Modify: `src/BeBoosted.Infrastructure/Ai/LocalHeuristicAiProvider.cs` (delegate `ParseDuration`, `ParseDeadline`, project matching to the new public static class; keep `SplitSentences` and `DefaultDurationFor` where they are)
- Test: `tests/BeBoosted.Tests/Ai/CapturePhraseParserTests.cs` (move the existing parsing tables here)

**Interfaces:**

```csharp
public enum CaptureHintKind { Deadline, Duration, Project }
public sealed record CaptureHint(CaptureHintKind Kind, string Label, string AccessibleLabel, int Start, int Length);

public static class CapturePhraseParser
{
    public static TimeSpan? ParseDuration(string text);
    public static DateOnly? ParseDeadline(string text, DateOnly today);
    public static (ProjectId Id, string Name)? MatchProject(string text, IReadOnlyList<(ProjectId Id, string Name)> projects);
    public static IReadOnlyList<CaptureHint> Hints(string text, DateOnly today, IReadOnlyList<(ProjectId Id, string Name)> projects);
}
```

- [x] **Step 1:** Move the parsing tests; add `Hints` tests (one of each kind with positions; nothing for empty text; no duplicate kinds, first match wins).
- [x] **Step 2: Implement.** `LocalHeuristicAiProviderTests` stay green unchanged. Commit: `refactor: capture phrase parsing moves to Application with hints`.

### Task D2: Hints and dismissals in `ChatViewModel`

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/ChatViewModel.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/ChatHintsTests.cs`

**Interfaces:** `ObservableCollection<CaptureHintViewModel> Hints` recomputed in `OnInputTextChanged`; `CaptureHintViewModel { Label, AccessibleName, DismissCommand }`; dismissed kinds held in a `HashSet<CaptureHintKind>` cleared on submit. After `ExtractTasksAsync`, each draft has dismissed attributes nulled (`Deadline`, `EstimatedDuration`, `ProjectId`). `bool ShowPreviewTag => captureModelSettings.Source != CaptureModelSource.Heuristic && Hints.Count > 0`. `ChatViewModel` gains `CaptureModelSettings` and `IProjectRepository` constructor dependencies (update `TestShell.Create`). `Placeholder` becomes the first-run sentence until `SettingKeys.ComposerFirstCaptureSent` (new key, bool) is set on first submit.

*Correction (2026-11-11):* `AiService.ExtractTasksAsync` saves the drafts itself when auto-add is on, so the dismissals are passed into it (optional `IReadOnlySet<CaptureHintKind>? dismissed`) and applied before auto-add; a dismissed project falls back to the scoped project. `ChatViewModel` also takes `ISettingsStore` for the first-run key.

- [x] **Step 1: Failing tests.** Typing the DECA sentence yields three hints with the exact labels; dismissing the deadline then submitting yields drafts with null deadlines; hints clear after submit; preview tag shows only with a model source; first-run placeholder flips after the first submit and persists across a new VM.
- [x] **Step 2: Implement.** Commit: `feat: live capture hints with dismiss`.

### Task D3: Composer view

**Files:**
- Modify: `src/BeBoosted.Desktop/Views/MainWindow.axaml` (collapsed composer strip and expanded panel), `MainWindow.axaml.cs`
- Test: `tests/BeBoosted.Desktop.Tests/Ui/ComposerUiTests.cs`

View: chips row under the input (`ItemsControl`, horizontal `WrapPanel`), each chip a `Border` `BrushLimeWash` with `RadiusSmall`, mono label, and a 20×20 `×` button with a 32×32 hit area; the `preview` tag at the row's end in pencil gray mono. The Send button is a `Button` with `Classes="primary"` (lime) at the right of the input in both states; Enter still submits.

- [x] **Step 1: Failing UI tests.** Chips render for the typed sentence in both collapsed and expanded states; the Send button exists, is named, and submits; the first-run placeholder renders on a clean profile. Capture `composer-hints-*`.
- [x] **Step 2: Implement.** Commit: `feat: composer chips and a visible Send`.

### Slice D gate

- [x] As before. Record under "Slice D".

---

# Slice E: Rank provenance and the project-level sort

**Spec review first.** Before E3, write `docs/superpowers/specs/2026-11-xx-project-level-sort-design.md` (one page) and get it approved. The question to settle: a project tier may break ties among tasks that share a rank or are unranked, and may paint a proportion bar on Week; it must never reorder user-ranked tasks and never render as a percentage or health score. If the review decides the proportion bar reads as a metric, drop E4 and keep E3's tier as a scheduler tie-break only.

## Design, in brief

**Rank provenance.** The `#2` chip currently opens a re-rank. It becomes a flyout: the comparisons that placed this task (`Above Lab app`, `Below Draft §2.1`, `Tied with Read 1 paper`), ties drawn with a lime-wash bracket, and a **Re-rank** button at the bottom that starts the existing flow. Same visual grammar as the Why flyout.

**Project-level sort.** One short comparison run per week on projects: "If only one project moves forward this week, which should it be?" The result is a project tier for the week. It is stored in its own tables and used as a tie-break in the scheduler among equal-rank or unranked tasks. Week's top bar gains a thin proportion bar of **scheduled** hours per project in the project accents, with mono labels; it shows how the week is actually allocated and makes no claim about progress.

## Copy

| Where | Text |
|---|---|
| Flyout heading | `Why #{2} · {This week}` |
| Trail rows | `Above {title}` / `Below {title}` / `Tied with {title}` |
| No comparisons (seeded rank) | `Placed from an earlier sort; no comparisons this time.` |
| Flyout action | `Re-rank` |
| Project sort prompt | `If only one project moves forward this week, which should it be?` |
| Project sort status | `Project Sort · This week · Comparison {3}` |
| Week bar accessible name | `Scheduled hours by project: {DECA 6 h, Schoolwork 4 h}` |

### Task E1: `GetDecisionTrail`

**Files:**
- Modify: `src/BeBoosted.Application/Prioritization/PrioritySortService.cs`
- Test: `tests/BeBoosted.Tests/Prioritization/PrioritySortServiceTests.cs`

**Interfaces:** `public IReadOnlyList<RankTrailEntry> GetDecisionTrail(PlanningPeriod period, TaskId taskId)`; `RankTrailEntry(TaskId Other, TrailRelation Relation)` with `TrailRelation { Above, Below, Tied }`, from `IPrioritizationRepository`'s decisions for the period that involve the task, most recent decision per pair wins.

- [x] Red→green: three decisions produce three entries with the right relation from the task's side; a later decision on the same pair supersedes; no decisions → empty. Commit: `feat: decision trail per rank`.

### Task E2: Rank flyout on Inbox and Daily rows

**Files:**
- Modify: `TaskRowViewModel.cs`, `DailyRowViewModel.cs`, `InboxViewModel.cs`, `DailyListViewModel.cs`, `InboxDrawerView.axaml`, `DailyTaskListView.axaml`
- Test: `RankFlyoutTests.cs` (VM + render)

**Interfaces:** rows gain `ObservableCollection<RankTrailRowViewModel> Trail` loaded lazily on flyout open (`LoadTrailCommand`), `string TrailHeading`, `bool HasTrail`, `string TrailEmptyText`; `RerankCommand` moves into the flyout. Titles resolve through the task repository.

- [x] Red→green: flyout lists the trail in the Copy's wording; empty state sentence; Re-rank still opens the re-rank session. Capture `rank-flyout-*`. Commit: `feat: a rank explains itself`.

*Correction (2026-11-11):* the heading's label is `Today` / `This week` only for the current period; a navigated day reads its short date (`Tue, Nov 4`) and a navigated week `Week of {MMM d}` (copy beyond the table). `RankTrailRowViewModel` is new. `InboxViewModel` takes `PrioritySortService` (for the trail) and `ITaskRepository` (for titles) as new dependencies, and `ShellViewModel` passes the planning period to the Inbox's ranks.

*Correction (2026-11-12, owner ruling):* a failed trail read says `Couldn't load the comparisons for this rank.` (`GuardedViewModelBase.TryRead`), not the guard's save sentence (`d6e0559`).

### Task E3: Project Sort (after spec approval)

**Files:**
- Create: `0017_project_ranks.sql` (`project_comparisons`, `project_ranks(period_key, project_id, rank, tier)`), `src/BeBoosted.Domain/Prioritization/ComparisonEngine.cs` (generic core extracted from `ComparisonSession`; `ComparisonSession` becomes a thin `TaskId` wrapper with an unchanged public surface), `ProjectComparisonSession.cs`, `IProjectPrioritizationRepository`, `SqliteProjectPrioritizationRepository`, `ProjectSortService`, `ProjectSortViewModel` (reuses `PrioritySortView` through a DataTemplate with the project prompt), shell command `StartProjectSort` enabled at ≥ 2 projects with open tasks
- Modify: `DeterministicScheduler.Plan` gains optional `IReadOnlyDictionary<ProjectId, PlanningTier>? projectTiers` used **only** as a tie-break after rank (before coverage shortfall)
- Test: engine extraction keeps every `ComparisonSessionTests` fact green unchanged; project session tests mirror the task ones; scheduler never reorders ranked tasks by project tier

- [x] Red→green per bullet. Commit: `feat: project-level sort as a scheduler tie-break`.

*Correction (2026-11-11):* E3 shipped as two commits for review size: the back end and scheduler (`feat: project-level sort as a scheduler tie-break`) and the Desktop surface (`feat: the project sort surface`). The scheduler's order is rank → project tier → deadline → (unranked only) shortfall → created; the spec's list put shortfall before deadline, and the code's order since B3 wins. The sort view binds a shared `SortSurfaceViewModel` that both sorts derive from; the project card is `ProjectSortCardViewModel` (`ProjectCardViewModel` already names the Projects index card).

*Correction (2026-11-12, owner ruling):* `Re-sort projects` is never disabled for want of something new. With nothing new it starts a full sort from scratch, and completing it replaces the week's comparisons and ranks in one transaction (`d6e0559`). This supersedes the Slice E spec's Re-sort rule.

### Task E4: Week proportion bar (if approved)

**Files:** `CalendarViewModel.cs` (`WeekAllocation` list of `(ProjectName, Minutes, Brush)` from the visible week's occurrences), `CalendarView.axaml` (a 4px bar under the Week header; segments proportional via the converter from B2; mono labels beneath, pencil gray).

- [x] Red→green: segments sum to scheduled minutes; tasks without a project form a graphite segment labeled `No project`; the bar is absent on Today. Capture `week-allocation-*`. Commit: `feat: week allocation bar`.

*Correction (2026-11-11):* the accessible name follows the approved spec, not the Copy table: durations spelled out and `no project` in lower case (`Scheduled hours by project: DECA 6 hours, Thesis 4 hours, no project 2 hours`). The bar shares the row E3 added under the Week header, with `Sort projects` at its right, so the Week canvas does not move between an empty and a scheduled week. The B2 converter was generalized into `ShareWidthConverter`, which `CoverageWidthConverter` now uses.

### Slice E gate

- [x] As before; migration 17. Record under "Slice E".

---

# Slice F: Margin questions and the local-folder linked File

**Spec review first.** Model-backed answers belong to project 2 (document content extraction and Ollama answers, named in the Drive spec's decomposition). Slice F builds the **surface** and the **anchor persistence** so that project 2 drops into it. Until then, answers come from `LocalHeuristicAiProvider` exactly as `AskProjectAsync` does today, scoped to the selected passage first and the project second. Write `docs/superpowers/specs/2026-11-xx-margin-questions-design.md` (one page) covering the anchor model and the selection UX, and a second page for the local-folder linked File generalization.

## Design, in brief

**Margin questions.** In a note's reading pane (and in exported Drive text once project 2 renders it), the user selects a passage and chooses **Ask about this**. The question is typed in a small field anchored beside the selection; the answer renders in an annotation column to the right of the reading pane, anchored to the passage, with the passage itself highlighted in lime wash. Annotations persist (they are `ai_answers` with an anchor) and survive reopening; invalidation marks them Needs review when the resource changes, exactly as answers do today.

**Local-folder linked File.** The Drive sync shape (list → plan → apply) is generalized: a `LinkedSourceKind` on the File (`drive` or `folder`), one `ILinkedSource` port with two implementations, `DriveSyncPlanner` renamed `LinkedSyncPlanner` over a source-neutral entry record. Folder items become Link resources with `file://` URLs opened by the reveal service; `.txt` and `.md` contents are indexed directly; everything else is title-and-path until project 2.

## Copy

| Where | Text |
|---|---|
| Selection action | `Ask about this` |
| Question placeholder | `Ask about the selected passage…` |
| Annotation header | `{Nov 6} · {Needs review}` (second part only when flagged) |
| Annotation actions | `Open source` · `Remove` |
| Link a folder flyout | `Link a folder on this computer` with a folder picker; error `That folder can't be read.` |
| Folder File status | `Synced just now` / `Synced {3 min} ago` / `Folder not found — it was moved or deleted.` |

### Task F1: Migration 0018 anchors on `ai_answers`

```sql
ALTER TABLE ai_answers ADD COLUMN anchor_resource_id TEXT REFERENCES resources (id) ON DELETE CASCADE;
ALTER TABLE ai_answers ADD COLUMN anchor_text TEXT;
ALTER TABLE ai_answers ADD COLUMN anchor_offset INTEGER;
CREATE INDEX idx_ai_answers_anchor ON ai_answers (anchor_resource_id);
```

- [x] Red→green: migration applies over version 17; `IAiProvenanceRepository` gains `GetAnnotations(ResourceId)`; `AiAnswer` gains an optional `Anchor(ResourceId, string Text, int Offset)`. Commit: `feat: migration 0018 answer anchors`.

### Task F2: `AskAboutPassageAsync`

**Files:** `AiService.cs`, `IAiProvider.cs` (new `AnswerPassageAsync(resource, passage, question, context)` with a default implementation delegating to `AnswerQuestionAsync` so `RoutedAiProvider` and the heuristic compile unchanged), tests on SQLite.

- [x] Red→green: the answer persists with its anchor; editing the note invalidates it to Needs review; deleting the resource cascades it. Commit: `feat: passage-anchored project answers`.

### Task F3: Annotation column in the File view

**Files:** `FileDetailViewModel.cs` (`Annotations`, `SelectionText`, `AskCommand`), `ResourceRowViewModel.cs` (preview inlines with a lime-wash `Run` background for anchored passages), `ProjectsView.axaml` (the reading pane becomes a two-column grid: text and a 280px annotation column; column hidden when there are no annotations and no selection), tests (VM + render).

- [x] Red→green: selecting text exposes the action; asking creates an annotation with the heading; the passage renders highlighted; a Needs-review annotation shows the flag; `Remove` deletes it. Capture `margin-questions-*`. Commit: `feat: margin questions`.

### Task F4: Linked source generalization and the folder source

**Files:** `0019_linked_source_kind.sql` (`ALTER TABLE project_files ADD COLUMN link_kind TEXT; UPDATE project_files SET link_kind = 'drive' WHERE drive_folder_id IS NOT NULL;`), `ILinkedSource` (+ `DriveLinkedSource` adapter over `IDriveClient`, `LocalFolderLinkedSource` over `System.IO`), `LinkedSyncPlanner` (renamed from `DriveSyncPlanner`; the entry record gains `SourceKind`), `LinkedSyncService` (renamed; the 2-minute throttle and one-sync rule unchanged), `ProjectService.CreateLinkedFile(projectId, title, LinkedSourceKind, root)`, the New File flyout gains the folder option, `FileDetailViewModel` status text per kind.

- [x] Red→green: every existing Drive planner and service test passes through the renamed types with no behavior change (assert by running them first); a folder with two files and a subfolder mirrors to two loose rows and one group; a `.md` file's text is indexed; a moved root records the folder-not-found problem and keeps the list; the reconciler ignores folder-linked Files. Capture `folder-linked-file-*`. Commit: `feat: a File can mirror a local folder`.

*Correction (2026-11-12, owner rulings):*
- The executable list is one constant of 31 extensions: the first 11, plus `.hta .cpl .pif .jse .vbe .wsh .msp .reg .url .appref-ms .application .jar .msc .scf .settingcontent-ms`, plus `.msix .msixbundle .appx .appxbundle .appinstaller` (`0f8f941`).
- A root that contains the data directory says `That folder contains BeBoosted's own data, so it can't be linked. Pick a folder inside it.` A root inside it, or equal to it, says `That folder is part of BeBoosted's own data, so it can't be linked.` (`d6e0559`).
- An online-only file (`Offline`, `RecallOnOpen` 0x40000 or `RecallOnDataAccess` 0x400000) is listed by title and path only and never opened (`964fd7c`).
- `What's in the folder appears here after a sync.` and `This folder is empty.` are approved.

*Correction (2026-11-13, owner ruling):* the extension list is an allowlist, not a denylist: Open is offered only for 29 document, image, audio and video types, and everything else offers `Show in folder` (`e0b7db8`; narrowed from 33 by `0dc49c7`, which takes `.xml`, `.doc`, `.xls` and `.ppt` off it). This replaces the 31-entry list. On the Desk an off-list item offers `Show in folder` in place of Open. `Show in folder` starts Explorer by its full path (`cdf4662`); an Open or a Show in folder that does not happen reads `Couldn't open '{name}'.` or `Couldn't show '{name}' in its folder.`, with the detail in the log and never in the notice; the log entry itself leaves out the file's path and keeps only the scheme and host of a web address (`f652670`) (`def09fb`, `97c6408`; copy approved 2026-11-13).

### Slice F gate

- [x] As before; migrations 18 and 19. Record under "Slice F".

---

# Slice G: The Horizon drawer

**Spec review first.** One page: the Horizon is the calendar at another zoom (eight weeks of deadlines), not a goal map. It shows deadlines, coverage, and nothing derived about progress. If the review reads it as a dashboard, cut G3 (drag to move a deadline) and ship G1–G2 as read-only.

## Design, in brief

A drawer like the Inbox, opened from a top-bar chip (`Wk 45 · 4 deadlines`) or `Ctrl+Shift+H`. Inside: a vertical ruled timeline of the next eight Monday-start weeks from the visible date. Each week is a row with a mono label (`WK 46 · Nov 10–16`) and a fine rule; each deadline is a tick on that rule with its task title, project chip, and the coverage rule from Slice B under it. The current week is marked with the lime today chip. Dragging a tick to another week row moves the deadline to the same weekday in that week (or the week's Friday when the weekday doesn't exist); the drop is undoable through the existing toast. Clicking a title opens the whole-task editor.

## Copy

| Where | Text |
|---|---|
| Chip | `Wk {45} · {4} deadlines` (`1 deadline`; `no deadlines`) |
| Week label | `WK {46} · {Nov 10–16}` |
| Empty week | `—` (mono, pencil gray, as a rule caption) |
| Empty horizon | `No deadlines in the next eight weeks.` |
| Undo toast after a move | `Deadline moved to {Fri, Nov 21}` with `Undo` |

### Task G1: `HorizonViewModel`

**Files:** `HorizonViewModel.cs`, `HorizonWeekViewModel.cs`, `HorizonDeadlineViewModel.cs`; `ShellViewModel` (`IsHorizonOpen`, `HorizonChipText`, Escape layering: Horizon closes before the Inbox drawer); tests.

- [x] Red→green: eight weeks from the visible date; deadlines bucketed by Monday-start week; coverage attached; chip text variants. Commit: `feat: horizon read model`.

**Visual decision (from mockups `A1` and `G1`):** the Horizon reuses Slice B's coverage control unchanged: a 2px rule, graphite for the scheduled share, hatched for the shortfall, mono label beneath. `G1-horizon-drawer.png` draws a thicker bar; `A1-today-coverage-reslot.png` is canonical.

### Task G2: Drawer view

**Files:** `HorizonDrawerView.axaml`, `MainWindow.axaml` (sibling of the Inbox drawer, same scrim), top-bar chip in `CalendarView.axaml`; render tests and screenshots `horizon-*`.

- [x] Red→green: chip opens the drawer; week rows and ticks render; the current week carries the lime chip; Escape closes. Commit: `feat: the Horizon drawer`.

### Task G3: Drag a deadline (if approved)

**Files:** drag source on the tick (reuse `TaskDragData` with a `Deadline` payload kind), drop target on week rows, `TaskService.UpdateDetails` through `TryMutate`, undo entry on the existing toast stack.

- [x] Red→green: dropping on a week moves the deadline to the same weekday; Undo restores it; a drop on the current week is a no-op. Commit: `feat: move a deadline on the Horizon`.

*Correction (2026-11-12):* the payload is its own format, `beboosted-deadline`, beside `TaskDragData`; the write is `CalendarService.UpdateTaskDetails` (there is no `TaskService`); the undo stack is a list of `IUndoEntry` (the owner's condition); "the current week" is the deadline's own week, and a target before today is a no-op too; a deadline can be moved only while the Calendar section shows.

### Slice G gate

- [x] As before. Record under "Slice G".

---

# Slice H: The four small holes

## Task H1: Repeating-occurrence exceptions (migration 0020)

```sql
CREATE TABLE occurrence_exceptions (
    block_id TEXT NOT NULL REFERENCES calendar_blocks (id) ON DELETE CASCADE,
    occurrence_date TEXT NOT NULL,
    kind INTEGER NOT NULL,            -- 1 skip, 2 moved
    moved_date TEXT, moved_start TEXT, moved_end TEXT,
    PRIMARY KEY (block_id, occurrence_date)
) STRICT;
```

**Files:** `OccurrenceException` domain record (validation: moved requires all three fields; a moved occurrence never crosses midnight), `IOccurrenceExceptionRepository`, `CalendarService.SkipOccurrence(id, date)`, `MoveOccurrence(id, date, newDate, start, end)`, `RestoreOccurrence(id, date)`; `GetOccurrences` applies exceptions (skip removes; moved relocates and carries the original occurrence date for completion and notes); the repeating session editor's THIS OCCURRENCE section gains **Skip this occurrence** and **Move only this occurrence** (date, start, end fields that appear on tick); Daily "Change time" on a repeating row routes to `MoveOccurrence` instead of the series edit; a moved or skipped occurrence shows a small mono `moved` / `skipped` chip and a **Restore** action.

Copy: `Skip this occurrence` · `Move only this occurrence` · `Restore to the schedule` · chips `moved`, `skipped` · confirmation none (restore is one click).

- [x] Red→green on SQLite: skip hides exactly one date; move relocates one and the series is unchanged on other dates; completion and notes stay keyed to the original date; cascade. VM: the editor section, the Daily route, the Restore action. Capture `occurrence-exception-*`. Commit: `feat: skip or move one occurrence`.

*Correction (2026-11-13):* built as five commits, H1a to H1e, because an occurrence could not carry its own times and five places expanded a repeating session without `GetOccurrences` (progress file, Decisions). Today's repeating rows had no `Change time` action and no series edit; the action is added and moves that one occurrence. *Owner ruling (2026-11-13):* every weekday figure resolves a moved occurrence to its effective date when it reads, and its `planned_minutes` is the moved duration at outcome time.

## Task H2: Swap or push on drop

**Files:** `TimelineSurfaceView.axaml.cs` (`OnDrop` detects an overlap with an existing local block), a `DropResolutionFlyout` (Swap / Push later / Overlap / Cancel), `CalendarService.SwapBlocks(a, b)` and `PushLater(anchor, displacedChain)` as one `mutations.Execute` each (push chains until a free slot, clamps to 23:59, refuses with `DomainException("Not enough room before midnight to push these sessions.")`), `TimelineDecorations` draws a second dashed ghost for the displaced block during hover.

Copy: `Swap with {title}` · `Push {title} later` · `Keep the overlap` · `Cancel`.

- [x] Red→green: swap exchanges times atomically; push moves a two-block chain; the midnight refusal rolls back; hover renders the displaced ghost; the flyout appears only on overlap with a **local** block (external events are never moved). Commit: `feat: swap or push on drop`.

*Correction (2026-11-13, owner ruling):* `OnDrop` handles only an Inbox task; moving an existing session is a separate gesture, and both are covered. **Swap** exchanges the two sessions' date and start, each keeping its length, and is offered only when an existing session is dropped onto exactly one other. **Push** puts the dragged session at the drop point and chains the overlapped ones after it; with several overlapped the line reads `Push {n} sessions later`. An Inbox drop gets Push, Keep the overlap and Cancel. External events, pending proposals and sessions with an outcome are never moved. A repeating target moves only that occurrence, through `MoveOccurrence`. Each choice is one transaction and records one `IUndoEntry`. Keyboard nudges keep today's behavior.

## Task H3: Session ledger

**Files:** `MutationLedger` (Desktop; session-only; `Record(string description, Action undo)`; capacity 50), entries added where mutations already succeed (outcomes, schedule, move/resize, unschedule, delete task with a snapshot recreated through `CalendarService.CreateTask` + `AddSession` with the original ids), `LedgerDrawerView` opened with `Ctrl+H` (same drawer pattern), rows `{time} · {description}` with an `Undo` button; the approval undo stack joins it.

Copy: heading `This session` · empty `Nothing to undo yet.` · row examples `Marked “Draft §2.1” done`, `Moved “Lab app” to 4:00 PM`, `Deleted “Read 1 paper” and 2 sessions`.

- [x] Red→green: each recorded mutation appears with its description; Undo reverses it and removes the entry; undoing a delete restores the task and sessions with the same ids; capacity trims the oldest. Capture `ledger-*`. Commit: `feat: a session ledger with undo`.

*Correction (2026-11-14, owner ruling):* the shortcut is `Ctrl+Shift+L` (`⌘⇧L` on macOS, where `⌘H` hides the app), and the footer reads its key text from `IKeymapService`. The copy table is the owner's of 2026-11-14 (progress file, "Owner rulings, 2026-11-14"), which also changes the approval toast to the mockup's wording and the deadline toast to `Moved the deadline of “{title}” to {Fri, Nov 21}`, and adds rows for an editor's removals and for skipping, moving and restoring one occurrence. Undoing a deleted task restores, with the same ids, everything the owner's list names.

## Task H4: Week compact card and date-picker polish

**Files:** `CalendarBlockView.axaml` (a `compact` class applied under 44px height: single line, title only, mono time on hover), `OverlapLayout` consumers pass column width so three-way overlaps switch to compact; the date pickers in both editors get a `Watermark`-free template with mono `MMM d, yyyy` display and a 32px hit area.

- [x] Red→green: a 20-minute block renders compact; a 3-way overlap renders compact; pickers show the formatted date. Capture `week-compact-*`. Commit: `fix: compact Week cards and legible date pickers`.

*Correction (2026-11-13, owner ruling):* there are two kinds of compact. A **crowded** card (three or more blocks sharing its time) is title-only, as the mockup draws it; the mockup shows only that case. A **short** card (under 44px tall, with the width) is one line with the time line dropped, and keeps its status beside the title (session label, lock, `Needs outcome`, `moved`); the title is trimmed with an ellipsis first, so the status always stays visible. "Title only" was written from the mockup without the status chips of a full-width block in mind. Every date field is Avalonia's `DatePicker`, which has no `Watermark`; the single `MMM d, yyyy` text is layered over the stock control, whose own parts stay in place, hidden.

### Slice H gate

- [x] As before; migration 20. Record under "Slice H".

---

# Program close

- [ ] Update `docs/implementation/BEBOOSTED_IMPLEMENTATION_REPORT.md` with a "Reality Loop (Slices A–H)" section following the per-phase template (scope, work completed, decisions, tests added, verification, screenshots, problems, limitations, commit).
- [ ] Bump `<Version>` in `src/BeBoosted.Desktop/BeBoosted.Desktop.csproj` to `1.2.0`; `.\bb install`; record the install result in the verification file.
- [ ] Merge order: `feature/drive-linked-files` → `main` first (it is unmerged), then `feature/reality-loop` → `main`.

## Known limitations carried by this program

- Calibration is descriptive and per project; it does not learn per weekday or per task kind.
- Calibration is an overrun factor; the app never learns that a task was over-estimated.
- The re-slot proposes within the current week only, and never when a draft is already open.
- The Desk embeds the full File surface rather than a read-only reading mode; edits made there are real.
- Live hints are the heuristic's preview even when a model performs the capture.
- Project tiers (if approved) only break ties; a user who wants projects to drive ordering still ranks tasks.
- Margin answers are heuristic until project 2 lands; the surface and anchors are built for it.
- The Horizon moves deadlines only to the same weekday of another week.
- The ledger is session-only and does not survive restart.
- A file first listed while online-only is not content-indexed after it is downloaded, until it is edited or renamed (owner, 2026-11-14).
- On a date field reached by Tab, a screen reader may say the field's name twice (the field and its inner button both carry it); this cannot be checked without a screen reader (owner, 2026-11-14).
- Undoing a deleted task does not bring back pending plan proposals for it; drafts are transient (owner, 2026-11-14).
- Inside an open date or time picker a screen reader hears nothing: the picker's columns have no accessible name or role, and the arrows change the value silently. This is Avalonia's picker as it is; the keyboard path through a picker is a sighted one (recorded 2026-11-14).
- Undoing a task's deletion does not restore the undo of the approval that scheduled its sessions: the delete already removes that approval's undo (recorded 2026-11-14).
- Undoing an older change out of order can be refused for good when a newer change removed what it needs. Undoing a session's removal after its task was deleted removes that entry, and the task's later restore lacks that session. Undo the newer change first (recorded 2026-11-14).
