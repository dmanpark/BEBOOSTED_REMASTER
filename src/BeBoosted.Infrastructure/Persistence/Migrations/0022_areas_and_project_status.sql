-- 0022: areas group projects; projects gain a status and an optional target date.
-- Additive: existing projects read as Active with no area and no date.
CREATE TABLE areas (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    sort_order INTEGER NOT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
ALTER TABLE projects ADD COLUMN area_id TEXT NULL REFERENCES areas (id) ON DELETE SET NULL;
ALTER TABLE projects ADD COLUMN status INTEGER NOT NULL DEFAULT 0;
ALTER TABLE projects ADD COLUMN target_date TEXT NULL;
