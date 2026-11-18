-- 0016: one handoff note per resolved session, keyed by block and occurrence date so each
-- repeating occurrence carries its own. Additive only: no backfill, no change to existing rows.
-- Deleting the block deletes its notes.
CREATE TABLE session_notes (
    block_id TEXT NOT NULL REFERENCES calendar_blocks (id) ON DELETE CASCADE,
    occurrence_date TEXT NOT NULL,
    note TEXT NOT NULL,
    written_at TEXT NOT NULL,
    PRIMARY KEY (block_id, occurrence_date)
) STRICT;
