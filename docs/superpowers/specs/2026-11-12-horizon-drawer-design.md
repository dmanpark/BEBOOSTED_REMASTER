# The Horizon drawer

Date: 2026-11-12

Status: Draft for review. This spec gates Slice G of `docs/superpowers/plans/2026-11-06-reality-loop-program.md`. It ends with the points the owner decides; each one has a recommendation.

## What it is

The Horizon is the calendar at another zoom: **eight Monday-start weeks of deadlines**, starting from the visible week. It shows deadlines, plus Slice B's coverage rule under each one, and nothing else.

It has no progress, no completion counts, no percentages, no streaks and no "on track" signal. The only number it shows is how many deadlines fall in the eight weeks, which is a calendar fact. Reference frame: mockup `G1-horizon-drawer.png`. Its coverage bar is drawn thicker than Slice B's; per the README, A1's 2px rule is canonical.

## What the code changes about the plan's sketch

- **No top-bar chips exist yet.** The Calendar header (`CalendarView.axaml`) has the period buttons, a title, `Week {n}` meta text, `New task`, and the Today/Week segment. The Horizon chip is the first chip there.
- **Weeks.** Week numbers are already ISO 8601 (`HeaderMeta`), and weeks start on Monday everywhere (`CalendarViewModel.WeekRange`). There is no `Wk 45` or `Nov 10–16` formatter; both are new and small.
- **Deadlines** are `DateOnly?` with no time of day. There is no ranged query, so open tasks are read once (`GetOpen()`) and filtered in memory. That is the same read the Inbox does.
- **Coverage** is reusable as it is: `new CoverageDisplay(coverage.For(task), today)` is an `ICoverageRow`, and `CoverageRuleView` renders it. The text label appears only when a deadline is underfunded within 14 days, which is what the mockup shows (only WK 45 has `3 h of 5 h`).
- **Drag-and-drop.** Only Inbox rows can be dragged (`TaskDragData`, format `beboosted-task`), and only the Week grid accepts drops. A deadline drag needs its **own data format**, so the Week grid can never mistake it for a task to schedule.
- **Undo.** The undo toast and `Ctrl+Z` serve plan approvals only. The stack is typed to proposal ids and the toast button is fixed to `UndoLastApprovalCommand`. An undoable deadline move needs the stack to hold a second kind of entry.
- **Changing a deadline** goes through `CalendarService.UpdateTaskDetails` (all four fields at once, so the current title, project and estimate are passed back unchanged), under `TryMutate`. Nothing stops a deadline from landing before the task's scheduled sessions. Coverage then simply stops counting the later ones, and the rule shows it.
- **Shortcuts.** No `Ctrl+Shift+` shortcut exists, so `Ctrl+Shift+H` is free. `IKeymapService` maps it to `⌘⇧H` on macOS.

## Design

**G1, read model.**
- `HorizonViewModel` holds eight `HorizonWeekViewModel`s. Week 1 is the Monday of the **visible** date (Today view → its week; Week view → that week).
- Each week has:
  - its ISO number;
  - its range (`Nov 10–16`, or `Dec 29–Jan 4` across months; en dash, no spaces);
  - `IsCurrentWeek` (contains today), which gets the lime chip;
  - its `HorizonDeadlineViewModel`s.
- Each deadline is an **open** task whose deadline falls in that week. It carries:
  - title;
  - project name;
  - deadline date;
  - weekday position (0–6, which places the tick along the rule);
  - its `CoverageDisplay`.
- Deadlines within a week are ordered by date, then title. Ticks on the same day stack.
- The chip text is `Wk {ISO week of the visible date} · {n} deadlines` (`1 deadline`, `no deadlines`), where *n* counts the eight weeks.
- The model reloads on `Calendar.DataChanged`, on navigation, and when the drawer opens. Each reload reads open tasks once and runs the coverage pass once.

**G2, the drawer.**
- It is a sibling of the Inbox drawer in `MainWindow.axaml` and shares the same non-modal scrim. It is anchored top-right under the Calendar header (the Inbox is top-left), so both can be open at once.
- **How it opens:** from the chip (a `ToggleButton` in the header's right group, before `New task`), or with `Ctrl+Shift+H`.
- **What it closes:** opening it closes the Desk, as the Inbox does. Escape closes the Horizon **before** the Inbox, slotted into `ShellViewModel.EscapePressed` just ahead of `IsInboxOpen`.
- **Week rows:** each is a mono week label, then a fine rule with a tick per deadline (title, then a project chip), then the coverage rule under it. A week with no deadlines shows `—` in pencil gray at the rule's end.
- **Empty state:** if all eight weeks are empty, the drawer says `No deadlines in the next eight weeks.`
- **Clicking a title** opens the whole-task editor (`Calendar.OpenTaskEditorForTask`).
- **Project chip:** the project name in a small cream chip built from existing tokens, as drawn. No new colors.
- **Captures:** `horizon-*` at 1440×960 and 1280×800, plus 1100×720 for the new drawer.

**G3, moving a deadline (if approved).**
- A tick is a drag source with its own format (`beboosted-deadline`, carrying the task id). Week rows accept it.
- **The drop rule:** a drop moves the deadline to the **same weekday** in the target week. Every Monday-start week has all seven weekdays, so the plan's "or Friday" fallback never applies.
- **Refused drops:** a drop on the deadline's own week does nothing, and so does a drop that would land before today. The row does not show itself as a drop target in either case.
- **The write** runs through `UpdateTaskDetails` under `TryMutate`, then reloads once and announces `DataChanged` once.
- **Undo:** the toast reads `Deadline moved to {Fri, Nov 21}` with `Undo`.
  - The undo stack becomes a list of entries that each know how to undo themselves: an approval entry with today's behavior, plus a deadline entry that restores the previous date.
  - The toast button and `Ctrl+Z` undo the newest entry, whichever kind it is.
  - The toast button's accessible name becomes `Undo`.
  - Approval undo behaves exactly as it does today, and its tests stay unedited.

## Copy

| Where | Text |
|---|---|
| Chip | `Wk {45} · {4} deadlines` / `Wk {45} · 1 deadline` / `Wk {45} · no deadlines` |
| Week label | `WK {46} · {Nov 10–16}` |
| Empty week | `—` |
| Empty horizon | `No deadlines in the next eight weeks.` |
| Undo toast | `Deadline moved to {Fri, Nov 21}` · `Undo` |
| Drawer title *(new)* | `Horizon` (as drawn) |
| Accessible names *(new)* | chip `Open the Horizon, {4} deadlines`; tick `{Draft §2.1}, {Thesis}, due {Fri, Nov 14}`; close `Close the Horizon` |

## Testing

- **G1:**
  - Eight weeks start at the visible week, and week ranges cross months and years correctly (ISO week 1 / 52 / 53).
  - Deadlines are bucketed by week, with completed and out-of-range tasks excluded.
  - Order within a week; coverage is attached.
  - All three chip variants.
  - Reload count: one task read and one coverage pass per reload.
- **G2:** with real clicks:
  - the chip opens the drawer;
  - the shortcut toggles it;
  - week rows and ticks render;
  - the current week carries the lime chip;
  - the empty week shows `—`, and the empty horizon shows its sentence;
  - Escape closes the Horizon first, then the Inbox;
  - clicking a title opens the editor.
- **G3:**
  - A drop moves the deadline to the same weekday, and Undo (toast and `Ctrl+Z`) restores it.
  - A drop on the deadline's own week, or before today, does nothing.
  - A deadline drag dropped on the Week grid schedules nothing.
  - Undo for plan approvals is unchanged.

## Known limitations

- Moving a deadline has no keyboard path in the Horizon. The whole-task editor's deadline field is the keyboard route.
- Deadlines due before the visible week (overdue ones) are not shown (decision 3).

## Owner decisions

1. **Ship G3 (drag to move a deadline).** *Recommended.* It moves a calendar fact on a calendar surface and derives nothing about progress. The alternative is G1 and G2 read-only, as the plan allows.
2. **Placement.** *Recommended:* a right-hand drawer that can be open together with the Inbox, with Escape closing the Horizon first. The alternative is opening one closing the other.
3. **Overdue deadlines.** *Recommended:* not shown, because Today and the Inbox already surface them and the Horizon looks forward. The alternative is an `Overdue` group above week 1, which would need new copy.
4. **Undo generalization in G3.** *Recommended:* one undo stack with two entry kinds, the toast button renamed `Undo`, and `Ctrl+Z` covering both.
5. **New copy:** the drawer title `Horizon` and the three accessible names above. Approve them or replace them.
