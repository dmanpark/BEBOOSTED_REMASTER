# Rank provenance and the project-level sort

Date: 2026-11-10

Status: Draft for review; gates Slice E of `docs/superpowers/plans/2026-11-06-reality-loop-program.md`

**Amended 2026-11-12.** The owner approved this spec on 2026-11-10 (the Status line above predates that). Later owner rulings supersede the text below where they differ; the body is left as approved.
- **Re-sort** ("When nothing is new, the action is disabled", and the Testing line that pins it): superseded. With nothing new, `Re-sort projects` starts a full sort from scratch, and completing it replaces the week's comparisons and ranks. Built in `d6e0559`.
- **Error handling** (a failed trail read "renders empty"): superseded. A failed trail read says `Couldn't load the comparisons for this rank.` Built in `d6e0559`.
- **What the tier does** (the ordering list, items 3 and 4): superseded. Deadline comes before coverage shortfall. Earliest deadline first keeps the most tasks feasible, and shortfall breaks ties between equal deadlines. Built that way in `f8b6ac9`; confirmed by the owner on 2026-11-12.

## Problem

Two gaps, one small and one that brushes the product's exclusions.

**A rank cannot explain itself.** Every planning proposal carries Why evidence; a `#2` chip carries nothing. The comparisons that placed it are in `comparisons` (migration 0004) and are replayed by `ComparisonSession` on every undo, but no surface shows them. A user who disagrees with a rank has only one move, re-rank, and no way to see what they answered.

**Priority is flat across projects.** Priority Sort compares tasks. "Is the lab app more important than §2.1" is a fair question; "is DECA more important than the thesis this week" is a different one that the app never asks, so a week can fill with one project's tasks because they happened to rank adjacent. The scheduler orders by rank, then deadline, then capture order. Nothing above the task level enters.

The second gap is where the exclusions matter. The approved design excludes "project progress percentages or project-health scores" and "a dashboard home screen." Anything that ranks projects or draws a bar per project has to be checked against that, and this spec does the checking rather than leaving it to the reviewer.

## Goals

- A rank chip opens a trail: the comparisons that placed the task, in the user's own answers, with ties visible.
- Once a week, the user can answer "if only one project moves forward this week, which should it be?" through the same comparison mechanic, and the answer shapes the plan.
- The Week view can show how the week's scheduled hours fall across projects, as an allocation the user can read, not a score the app awards.
- Task ranks the user set are never reordered by anything in this spec.

## Non-goals

- No project tier on Today. The prompt is weekly; a daily project sort would ask the same question seven times.
- No project tier that overrides a task rank. Project tiers break ties only (see Behavior).
- No percentages, no "on track" states, no per-project progress. The allocation bar shows scheduled minutes and nothing derived from outcomes.
- No tier chips on project cards, folio cards, or the Projects index. The tier lives in the sort result and the scheduler.
- No change to `ComparisonSession`'s public surface or to any existing Priority Sort test.
- No change to dense ranking, tiers-in-thirds, or the persisted task-rank format.

## Exclusion check

The two exclusions this spec touches, and why each feature stays on the right side of them:

| Exclusion | Feature | Why it does not trip it |
|---|---|---|
| Project progress percentages or health scores | Allocation bar | The bar's input is scheduled minutes in the visible week, from `CalendarService.GetOccurrences`. It never reads outcomes, completions, or the ledger. It cannot say a project is behind; it can only say how the week is spent. Labels are hours (`DECA 6 h`), never a fraction. |
| Project progress percentages or health scores | Project tier | A tier is the user's own answer to a comparison, stored like a task rank, and shown only on the sort's result stage. It is never derived from data. |
| Dashboard home screen | Allocation bar | One 4px rule under the Week header, hidden when the week has nothing scheduled. It is not a card, has no title, and the Week canvas keeps every pixel it has today. |
| Silent AI changes | Project tier in the scheduler | The scheduler is deterministic and user-ranked tasks keep their order; the tier appears in Why evidence (`PRIORITY · DECA protected this week`) when it decided a placement. |

If the reviewer judges the bar a metric regardless, Task E4 is cut and the tier stays as a scheduler tie-break only (the plan already says so). If the reviewer judges the tier itself a health score, Slice E ships E1–E2 (the trail) alone.

## Behavior

### The rank trail (E1, E2)

The `#n` chip on Inbox and Daily rows becomes a flyout trigger. The flyout:

- Heading: `Why #{n} · {Today | This week}`.
- One row per task this task was compared against in the current period, most recent decision per pair: `Above {title}`, `Below {title}`, `Tied with {title}`. Tied rows carry a 3px lime-wash bracket on the left. Rows are ordered Above, Tied, Below, then by title.
- A task whose rank came from a seed (an incremental sort that never asked about it) shows `Placed from an earlier sort; no comparisons this time.`
- One action at the bottom, `Re-rank`, which starts the existing re-rank session. The chip's current direct-to-re-rank behavior moves here; nothing else about re-rank changes.

The trail reads `comparisons` for the period through `IPrioritizationRepository`. It is derived, never stored.

### The project sort (E3)

**Entry.** A quiet text action under the Week header (beside the allocation bar when present): `Sort projects`, or `Re-sort projects` once the week has project ranks. Enabled when at least two projects have an open task. There is no rail item, no drawer item, and no shortcut.

**Candidates.** Projects with at least one open task. Tasks without a project do not form a candidate; they are planned by task rank alone.

**The session.** The same full-screen surface as Priority Sort, with:

- Prompt: `If only one project moves forward this week, which should it be?`
- Two cards: project name, accent edge in the project's color, mono metadata `{4} open tasks · {6 h} scheduled`.
- `Too tough to decide [T]`, Back, Escape to abandon (writes nothing), the estimated-progress strip.
- Status: `Project Sort · This week · Comparison {n}`.
- No "Build my plan now": with two to six projects the session is three to eight questions, and an early exit would leave projects at a shared trailing ordinal that the scheduler would then treat as a tie, which is the state they were in before the sort.

**Result.** Dense ordinal ranks and tiers in thirds, exactly as task ranking does, shown on the result stage under `Protect now / Advance next / Can wait` with the project names. Persisted per week.

**Re-sort.** A re-sort is incremental like the task sort: the saved project order seeds the session and only projects that gained their first open task since the last sort are asked about. When nothing is new, the action is disabled.

### What the tier does (E3)

Inside `DeterministicScheduler.Plan`, ordering becomes:

1. task rank (user-set; unchanged)
2. **project tier, among tasks that share a rank or have none** (Protect now → Advance next → Can wait → no tier)
3. coverage shortfall, among unranked tasks (Slice B)
4. deadline
5. capture order

Rule 1 is absolute: a `#1` task in a Can-wait project is still planned before a `#2` task in a Protect-now project. The tier never changes a user's answer; it decides between tasks the user did not order.

When the tier decided a placement (two candidates shared a rank or were unranked, and the tier split them), the Why `Priority` line reads `{DECA} protected this week` / `{DECA} advancing this week`. When rank alone decided, the existing `Rank #n · above …` line stays.

### The allocation bar (E4, if approved)

Under the Week header, a 4px horizontal bar whose segments are the visible week's **scheduled** minutes per project, in project accent colors, with tasks that have no project as a graphite segment. External events are excluded (they have no project and are not the user's work). Pending proposals are excluded (they are not scheduled yet).

- Mono labels beneath each segment in pencil gray: `DECA 6 h`, `Thesis 4 h`, `No project 2 h`. Segments narrower than their label show no label; the accessible name carries the full list.
- Hidden on Today. Hidden when the week has no scheduled sessions.
- Nothing else: no total, no target, no comparison to last week.

Accessible name: `Scheduled hours by project: {DECA 6 hours, Thesis 4 hours, no project 2 hours}`.

## Copy

| Where | Text |
|---|---|
| Trail heading | `Why #{2} · {This week}` |
| Trail rows | `Above {title}` / `Below {title}` / `Tied with {title}` |
| Trail, seeded rank | `Placed from an earlier sort; no comparisons this time.` |
| Trail action | `Re-rank` |
| Week action | `Sort projects` / `Re-sort projects` |
| Project prompt | `If only one project moves forward this week, which should it be?` |
| Project card metadata | `{4} open tasks · {6 h} scheduled` (`1 open task`; `nothing scheduled`) |
| Project status line | `Project Sort · This week · Comparison {3}` |
| Why PRIORITY, tier-decided | `{DECA} protected this week` / `{DECA} advancing this week` |
| Bar labels | `{DECA} {6 h}` · `No project {2 h}` |
| Bar accessible name | `Scheduled hours by project: {…}` |

## Components

### `BeBoosted.Domain` — `ComparisonEngine<TId>`

The adaptive binary-insertion core of `ComparisonSession` (seed groups, insert list, answer log, replay, undo, `BuildRanking`, `Progress`) extracted into a generic class over `TId : struct, IEquatable<TId>`. `ComparisonSession` becomes a thin wrapper over `ComparisonEngine<TaskId>` with its public surface unchanged, and every existing `ComparisonSessionTests` fact must pass without edits; that is the proof the extraction is pure. `ProjectComparisonSession` wraps `ComparisonEngine<ProjectId>` and returns `ProjectRank(ProjectId, int Rank, PlanningTier Tier)`.

### Migration `0017_project_ranks.sql`

```sql
CREATE TABLE project_comparisons (
    period_key TEXT NOT NULL,
    left_project_id TEXT NOT NULL REFERENCES projects (id) ON DELETE CASCADE,
    right_project_id TEXT NOT NULL REFERENCES projects (id) ON DELETE CASCADE,
    result INTEGER NOT NULL,
    decided_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_project_comparisons_period ON project_comparisons (period_key);

CREATE TABLE project_ranks (
    period_key TEXT NOT NULL,
    project_id TEXT NOT NULL REFERENCES projects (id) ON DELETE CASCADE,
    rank INTEGER NOT NULL,
    tier INTEGER NOT NULL,
    PRIMARY KEY (period_key, project_id)
) STRICT;
```

Deleting a project removes its rows; the next sort treats the week as having one fewer candidate.

### `BeBoosted.Application`

- `PrioritySortService.GetDecisionTrail(PlanningPeriod, TaskId)` → `IReadOnlyList<RankTrailEntry>`; `RankTrailEntry(TaskId Other, TrailRelation Relation)`; `TrailRelation { Above, Below, Tied }`.
- `IProjectPrioritizationRepository`: `GetDecisions`, `AppendDecisions`, `GetRanks`, `ReplaceRanks`, mirroring the task repository.
- `ProjectSortService`: `StartIncrementalSession(period, liveProjects)`, `Complete(session)`, `GetTierLookup(period)` → `IReadOnlyDictionary<ProjectId, PlanningTier>`.
- `DeterministicScheduler.Plan` gains `IReadOnlyDictionary<ProjectId, PlanningTier>? projectTiers = null`; `PlanningService.CreateDraft` passes `GetTierLookup(ForWeek(...))` (also for Today drafts: the week's tier applies to its days).

### `BeBoosted.Desktop`

- `TaskRowViewModel`, `DailyRowViewModel`: `Trail`, `TrailHeading`, `HasTrail`, `TrailEmptyText`, `LoadTrailCommand`; `RerankCommand` moves into the flyout.
- `ProjectSortViewModel`: reuses `PrioritySortView` through a DataTemplate keyed on the view-model type; cards bind name, accent brush, metadata.
- `ShellViewModel`: `ActiveProjectSort`, `StartProjectSortCommand` with `CanStartProjectSort`; Escape layering identical to the task sort.
- `CalendarViewModel`: `WeekAllocation` (list of `(Name, Minutes, Brush)`), `HasWeekAllocation`, `WeekAllocationAccessibleName`; `CalendarView.axaml` renders the bar.

## Data flow

Trail: chip click → `LoadTrailCommand` → `GetDecisionTrail` → rows; no writes.

Project sort: Week action → shell builds the live project set from `IProjectRepository.GetAll()` filtered by open tasks → `ProjectSortService.StartIncrementalSession` → the overlay → `Complete` persists decisions and ranks in one transaction → `Calendar.Reload()` so the next draft reads the tier.

Allocation: `CalendarViewModel.Reload()` on Week sums occurrence minutes by `task.ProjectId` over the visible range, excluding external events and proposals.

## Error handling

The trail and the bar are reads; a failure surfaces through the existing `GuardedViewModelBase` refresh path and the row or bar renders empty. `ProjectSortService.Complete` is guarded at its construction site in the shell exactly as the task sort is (failure-reporting spec, "the constructor case"). A `SqliteException` on completion reports `Couldn't save the project order — nothing was changed. Try again.` and leaves the previous ranks in place.

## Testing

Domain: every existing `ComparisonSessionTests` fact unchanged and green after the extraction; `ProjectComparisonSession` mirrors the seeded, tie, undo, and incremental facts; the scheduler never reorders ranked tasks by tier (the test that matters most); tier splits a shared rank and the unranked set; tier precedes coverage shortfall for unranked tasks.

Application / SQLite: project decisions and ranks round-trip per period; deleting a project cascades both tables; `GetDecisionTrail` returns the most recent decision per pair with the right relation from the task's side; a seeded task yields an empty trail.

Desktop: the flyout renders the Copy's rows and the seeded sentence; Re-rank still opens the re-rank session; `Sort projects` is disabled under two candidate projects and after a sort with nothing new; the project overlay shows accent-edged cards and completes to the tiered result; the bar is absent on Today and on an empty week; segments sum to scheduled minutes; external events and proposals are excluded; the accessible name lists every segment. Screenshots `rank-flyout-*`, `project-sort-*`, `week-allocation-*` at both sizes.

## Known limitations

- The project tier is weekly. A Today draft uses the enclosing week's tier, which may have been set before today's tasks existed.
- A task without a project never benefits from a tier and never blocks one; "No project" is a bucket on the bar, not a candidate in the sort.
- The trail shows pairs the user actually answered; a rank implied by transitivity (A above B, B above C) shows no row for A against C.
- The allocation bar reflects the visible week's approved sessions only. Hours in pending proposals appear once the draft is approved.
- The `ComparisonEngine<TId>` extraction is a refactor of a well-tested class; the unchanged test suite is its safety net, and no new behavior is added to the task sort.
