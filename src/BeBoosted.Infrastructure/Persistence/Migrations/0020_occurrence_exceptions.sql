-- 0020: one exception per occurrence of a repeating session, keyed by block and the
-- occurrence's original date: skipped (kind 1) or moved to its own date and times (kind 2).
-- Additive only: no backfill, no change to existing rows. Deleting the block deletes its
-- exceptions.
CREATE TABLE occurrence_exceptions (
    block_id TEXT NOT NULL REFERENCES calendar_blocks (id) ON DELETE CASCADE,
    occurrence_date TEXT NOT NULL,
    kind INTEGER NOT NULL,            -- 1 skip, 2 moved
    moved_date TEXT, moved_start TEXT, moved_end TEXT,
    PRIMARY KEY (block_id, occurrence_date)
) STRICT;
