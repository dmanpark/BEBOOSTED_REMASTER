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
