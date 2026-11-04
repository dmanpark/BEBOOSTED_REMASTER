ALTER TABLE project_files ADD COLUMN drive_folder_id TEXT NULL;       -- null = ordinary File
ALTER TABLE project_files ADD COLUMN drive_last_synced_at TEXT NULL;
ALTER TABLE project_files ADD COLUMN drive_sync_problem INTEGER NOT NULL DEFAULT 0;
ALTER TABLE project_files ADD COLUMN drive_problem_at TEXT NULL;
ALTER TABLE resource_groups ADD COLUMN drive_folder_id TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_file_id TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_mime_type TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_modified_time TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_path TEXT NULL;
CREATE UNIQUE INDEX ix_resources_drive_item ON resources(file_id, drive_file_id)
  WHERE drive_file_id IS NOT NULL;
CREATE UNIQUE INDEX ix_groups_drive_folder ON resource_groups(file_id, drive_folder_id)
  WHERE drive_folder_id IS NOT NULL;
