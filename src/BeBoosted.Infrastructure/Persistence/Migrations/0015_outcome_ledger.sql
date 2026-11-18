-- 0015: keep what each resolved session said about its plan. Written in the same
-- transaction as the outcome; cleared when the outcome is taken back. Didn't-happen
-- rows are kept for history but excluded from duration calibration. Sessions already
-- marked Done before the ledger existed are backfilled below, so calibration does not
-- start from zero on upgrade.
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

-- Backfill: one row per one-off local task session already marked Done and already ended
-- (local wall clock; date and time compared as like-formatted text, as the repository's
-- elapsed-session query does). Needs-more-time is skipped (its remaining time is unknown),
-- as are sessions not yet ended. A task whose project no longer exists (tasks.project_id has
-- no foreign key) gets a NULL project. Stored times are HH:mm:ss.fffffff, so planned minutes come
-- from the hour and minute fields.
INSERT INTO session_outcomes
    (block_id, occurrence_date, task_id, project_id, outcome, planned_minutes,
     remaining_minutes, recorded_at)
SELECT b.id,
       b.date,
       b.task_id,
       p.id,
       1,
       (CAST(substr(b.end_time, 1, 2) AS INTEGER) * 60 + CAST(substr(b.end_time, 4, 2) AS INTEGER))
         - (CAST(substr(b.start_time, 1, 2) AS INTEGER) * 60 + CAST(substr(b.start_time, 4, 2) AS INTEGER)),
       NULL,
       COALESCE(b.outcome_recorded_at, b.modified_at)
FROM calendar_blocks b
JOIN tasks t ON t.id = b.task_id
LEFT JOIN projects p ON p.id = t.project_id
WHERE b.kind = 1 AND b.outcome = 1 AND b.recurrence IS NULL AND b.provider = 'local'
  AND (b.date < date('now', 'localtime')
       OR (b.date = date('now', 'localtime')
           AND substr(b.end_time, 1, 8) <= strftime('%H:%M:%S', 'now', 'localtime')));

-- The estimate the user first gave, kept when Needs more time replaces the working one.
ALTER TABLE tasks ADD COLUMN original_estimate_minutes INTEGER;
UPDATE tasks SET original_estimate_minutes = estimated_minutes WHERE original_estimate_minutes IS NULL;
