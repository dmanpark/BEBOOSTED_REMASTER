-- 0025: indexes for the section lookups that cascade and SET NULL scans hit.
CREATE INDEX idx_item_attachments_resource ON item_attachments (resource_id);
CREATE INDEX idx_tasks_section_item ON tasks (section_item_id);
