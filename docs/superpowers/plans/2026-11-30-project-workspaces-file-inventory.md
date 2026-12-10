# Project Workspaces: File inventory (Task B0, anonymised)

Date: 2026-12-01. The repository is public, so this version carries no real names: projects are `P1…`, Files `F1…`, groups `G1…` within their File. The full inventory with real titles lives outside every repository, beside the owner's database copy, and is never committed (owner ruling, 2026-12-01).

How it was read: `tools/inventory.sql` against a copy of the laptop profile's `beboosted.db`. A 0-byte `beboosted.db-wal` and a `-shm` were beside the copy, so `.db`, `-wal` and `-shm` were copied together to a temp folder and that copy was opened normally (WAL applied); the originals were hashed before and after and are unchanged.

## Totals

| projects | files | groups | cards | open_tasks | schema_version |
|---|---|---|---|---|---|
| 6 | 6 | 0 | 19 | 10 | 20 |

## Files

| Project | File | Linked | Groups | Documents | Links | Notes | Images | Cards | Owner: whole / split |
|---|---|---|---|---|---|---|---|---|---|
| P1 | (no Files) |  |  |  |  |  |  |  |  |
| P2 | (no Files) |  |  |  |  |  |  |  |  |
| P3 | (no Files) |  |  |  |  |  |  |  |  |
| P4 | F1 | Drive | 0 | 0 | 2 | 0 | 0 | 2 | whole |
| P4 | F2 | Drive | 0 | 0 | 4 | 0 | 0 | 4 | whole |
| P4 | F3 |  | 0 | 7 | 0 | 0 | 0 | 7 | whole |
| P5 | (no Files) |  |  |  |  |  |  |  |  |
| P6 | F4 |  | 0 | 1 | 0 | 0 | 0 | 1 | whole |
| P6 | F5 |  | 0 | 2 | 0 | 0 | 0 | 2 | whole |
| P6 | F6 |  | 0 | 3 | 0 | 0 | 0 | 3 | whole |

Linked: `Drive` or `Folder` for a File that mirrors a source; blank for an ordinary File. Cards are resources of every kind.

**Owner's marks (2026-12-01): every File is "whole"; no File needs splitting.** Most Files move whole to a new narrow project, one stays where it is, and one test-data File will be deleted rather than moved. With no real split, the seeder's Slice B split sample stays synthetic. 10 tasks are open, so no bulk task move is needed. The owner said go for B1 on 2026-12-01.

## Groups

| Project | File | Group | Cards |
|---|---|---|---|
| P4 | F1 | (no group) | 2 |
| P4 | F2 | (no group) | 4 |
| P4 | F3 | (no group) | 7 |
| P6 | F4 | (no group) | 1 |
| P6 | F5 | (no group) | 2 |
| P6 | F6 | (no group) | 3 |
