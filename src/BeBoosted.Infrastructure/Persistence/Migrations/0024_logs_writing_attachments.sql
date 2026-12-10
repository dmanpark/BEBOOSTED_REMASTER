-- 0024: log entries, the Writing section's note, log labels, and cards attached to items.
CREATE TABLE log_entries (
    id TEXT PRIMARY KEY NOT NULL,
    section_id TEXT NOT NULL REFERENCES project_sections (id) ON DELETE CASCADE,
    logged_on TEXT NOT NULL,
    title TEXT NOT NULL,
    result REAL NULL,
    note TEXT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_log_entries_section ON log_entries (section_id, logged_on);
ALTER TABLE project_sections ADD COLUMN note_resource_id TEXT NULL REFERENCES resources (id) ON DELETE SET NULL;
ALTER TABLE project_sections ADD COLUMN result_unit TEXT NULL;
ALTER TABLE project_sections ADD COLUMN higher_is_better INTEGER NOT NULL DEFAULT 1;
CREATE TABLE item_attachments (
    item_id TEXT NOT NULL REFERENCES section_items (id) ON DELETE CASCADE,
    resource_id TEXT NOT NULL REFERENCES resources (id) ON DELETE CASCADE,
    sort_order INTEGER NOT NULL,
    PRIMARY KEY (item_id, resource_id)
) STRICT;
