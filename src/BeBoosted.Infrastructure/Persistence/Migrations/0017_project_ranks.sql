-- 0017: the weekly project sort. Its answers and the resulting project order live in their own
-- tables, keyed by planning period like the task sort's. Additive only: no backfill, no change
-- to existing rows. Deleting a project deletes its rows in both tables.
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
