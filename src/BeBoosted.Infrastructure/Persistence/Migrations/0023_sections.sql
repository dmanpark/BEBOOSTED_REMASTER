-- 0023: sections inside a project and the items in them; tasks may point at one item.
-- Additive: existing projects have no sections and existing tasks no item.
CREATE TABLE project_sections (
    id TEXT PRIMARY KEY NOT NULL,
    project_id TEXT NOT NULL REFERENCES projects (id) ON DELETE CASCADE,
    kind INTEGER NOT NULL,
    title TEXT NOT NULL,
    number_label TEXT NULL,
    sort_order INTEGER NOT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_project_sections_project ON project_sections (project_id);
CREATE TABLE section_items (
    id TEXT PRIMARY KEY NOT NULL,
    section_id TEXT NOT NULL REFERENCES project_sections (id) ON DELETE CASCADE,
    title TEXT NOT NULL,
    status INTEGER NOT NULL DEFAULT 0,
    number REAL NULL,
    spec TEXT NULL,
    sort_order INTEGER NOT NULL,
    done_at TEXT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_section_items_section ON section_items (section_id);
ALTER TABLE tasks ADD COLUMN section_item_id TEXT NULL REFERENCES section_items (id) ON DELETE SET NULL;
