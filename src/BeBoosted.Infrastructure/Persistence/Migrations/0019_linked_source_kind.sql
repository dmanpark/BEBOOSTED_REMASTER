-- 0019: a linked File names what it mirrors (link_kind: 'drive' or 'folder'; null for an
-- ordinary File), and folder identity gets its own columns so the drive_* identity columns keep
-- meaning Drive. The sync-status columns (drive_last_synced_at, drive_sync_problem,
-- drive_problem_at) describe the link, not Drive, and serve both kinds. Additive only: the one
-- existing value written is the new link_kind on Files that already mirror a Drive folder.
ALTER TABLE project_files ADD COLUMN link_kind TEXT;
UPDATE project_files SET link_kind = 'drive' WHERE drive_folder_id IS NOT NULL;
ALTER TABLE project_files ADD COLUMN folder_root TEXT;
ALTER TABLE resources ADD COLUMN folder_item_path TEXT;
ALTER TABLE resources ADD COLUMN folder_modified_time TEXT;
ALTER TABLE resource_groups ADD COLUMN folder_item_path TEXT;
CREATE UNIQUE INDEX ix_resources_folder_item ON resources(file_id, folder_item_path) WHERE folder_item_path IS NOT NULL;
CREATE UNIQUE INDEX ix_groups_folder_item ON resource_groups(file_id, folder_item_path) WHERE folder_item_path IS NOT NULL;
