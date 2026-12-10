-- File inventory for the Project Workspaces program (Task B0).
-- Read-only: run against a COPY of beboosted.db opened read-only, e.g.
--   sqlite3 "file:<copy>?mode=ro"  or  sqlite3.connect("file:<copy>?mode=ro", uri=True)
-- If a -wal came with the copy, copy .db and -wal together to a temp folder and open that copy
-- normally so the WAL is applied. Never use immutable=1 (it skips the WAL).
-- Output holds real project, File and group titles: keep it outside every repository.
-- Resource kinds: 0 Document, 1 Link, 2 Note, 3 Image.
-- Statements are separated by a line holding only "-- next"; each returns one table.

-- 1. Every project, its Files, link kind, group count, and card counts by kind.
--    Projects without Files appear once with NULL File columns.
SELECT
    p.name                                              AS project,
    f.title                                             AS file,
    f.link_kind                                         AS link_kind,
    (SELECT COUNT(*) FROM resource_groups g WHERE g.file_id = f.id)          AS groups,
    (SELECT COUNT(*) FROM resources r WHERE r.file_id = f.id AND r.kind = 0) AS documents,
    (SELECT COUNT(*) FROM resources r WHERE r.file_id = f.id AND r.kind = 1) AS links,
    (SELECT COUNT(*) FROM resources r WHERE r.file_id = f.id AND r.kind = 2) AS notes,
    (SELECT COUNT(*) FROM resources r WHERE r.file_id = f.id AND r.kind = 3) AS images,
    (SELECT COUNT(*) FROM resources r WHERE r.file_id = f.id)                AS cards
FROM projects p
LEFT JOIN project_files f ON f.project_id = p.id
ORDER BY p.name COLLATE NOCASE, f.title COLLATE NOCASE;
-- next

-- 2. Each group's card count, plus the cards in no group, per File.
SELECT
    p.name                       AS project,
    f.title                      AS file,
    COALESCE(g.title, '(no group)') AS grp,
    COUNT(r.id)                  AS cards
FROM project_files f
JOIN projects p ON p.id = f.project_id
LEFT JOIN resources r ON r.file_id = f.id
LEFT JOIN resource_groups g ON g.id = r.group_id
GROUP BY f.id, g.id
UNION ALL
SELECT p.name, f.title, g.title, 0
FROM resource_groups g
JOIN project_files f ON f.id = g.file_id
JOIN projects p ON p.id = f.project_id
WHERE NOT EXISTS (SELECT 1 FROM resources r WHERE r.group_id = g.id)
ORDER BY 1 COLLATE NOCASE, 2 COLLATE NOCASE, 3 COLLATE NOCASE;
-- next

-- 3. Totals, open tasks and schema version, for cross-checking.
SELECT
    (SELECT COUNT(*) FROM projects)        AS projects,
    (SELECT COUNT(*) FROM project_files)   AS files,
    (SELECT COUNT(*) FROM resource_groups) AS groups,
    (SELECT COUNT(*) FROM resources)       AS cards,
    (SELECT COUNT(*) FROM tasks WHERE is_completed = 0) AS open_tasks,
    (SELECT MAX(version) FROM schema_migrations) AS schema_version;
