-- 0021: Board cards. A pin and, for linked cards, a name that sync never overwrites.
-- Additive only: existing rows read as unpinned with no custom title.
ALTER TABLE resources ADD COLUMN pinned_at TEXT NULL;
ALTER TABLE resources ADD COLUMN custom_title TEXT NULL;
