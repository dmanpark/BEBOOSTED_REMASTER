# Google Drive linked Files: verification record

Date: 2026-11-03
Branch: feature/drive-linked-files
HEAD when verified: b40aa00 (plus this commit: version 1.1.0, format-only fixes, this record)

## Gates

| Command | Result |
| --- | --- |
| `dotnet build BeBoosted.slnx -warnaserror` | 0 warnings, 0 errors, exit 0 |
| `dotnet format BeBoosted.slnx --verify-no-changes` | First run exit 2 (import ordering in `ProjectsViewModel.cs` and `DriveSyncPlannerTests.cs`, whitespace in `ProjectDetailViewModel.cs`). Ran `dotnet format BeBoosted.slnx`; re-verify exit 0. Changes are style-only and are included in the commit. |
| `dotnet test BeBoosted.slnx` | BeBoosted.Tests: 756 passed, 0 failed, 0 skipped. BeBoosted.Desktop.Tests: 808 passed, 0 failed, 4 skipped (the pre-existing opt-in tests). |

## Disposable-profile startup check

1. Copied `%LOCALAPPDATA%\BeBoosted\beboosted.db` (no -wal/-shm present) and `resources\` to a scratch folder; originals untouched.
2. Before launch, from the copy (read-only): max migration 13; projects 6, project_files 4, resources 13, resource_groups 0.
3. Built Release; launched `src\BeBoosted.Desktop\bin\Release\net10.0\BeBoosted.exe` with `BEBOOSTED_DATA_DIR` set to the scratch folder. Main window appeared after 3 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0 (no kill).
4. Results:
   - Log line: `Applied migration 14 drive_linked_files`.
   - Max migration version: 14.
   - projects 6 -> 6, project_files 4 -> 4, resources 13 -> 13 (id, title, stored_path, group_id identical), resource_groups 0 -> 0; no new rows.
   - All drive_* columns (`project_files`: drive_folder_id, drive_last_synced_at, drive_sync_problem, drive_problem_at; `resources`: drive_file_id, drive_mime_type, drive_modified_time, drive_path; `resource_groups`: drive_folder_id) are NULL/0 on every existing row.

## Live check (2026-11-04, installed v1.1.0, with the user)

BeBoosted is connected as the work account contactus@oriafoundations.org. The test folder "BeBoosted test" belongs to darianpark1205 and is shared with that account.

1. Connect, and link NASA Spaceapp 2026. Both docs appear. Result: PASSED (the user). A later sync picked up 2 docs a teammate had added, so the File showed 4.
2. Ask a project question using a word that appears only in "Track Ideas"; it is cited. Result: not run; the user skipped this step.
3. Go offline and Sync now. See "Couldn't reach Google Drive - showing the list from ..."; the list is kept. Result: PASSED (the user).
4. In a folder the user owns, add, rename, and remove a doc and a subfolder, syncing after each change. Result: PASSED. Each change below took one Sync now:
   - Linking: Doc A loose, and group "Sub" holding Doc B.
   - Doc A renamed, Doc C added, and Doc B trashed: shows "Doc A renamed" and "Doc C", and "Sub" with 0 items.
   - Root folder trashed: "You no longer have access to this folder, or it was deleted."; the list is kept.
   - Root folder restored: "Synced just now"; Drive restored Doc B with it, so it returned to "Sub".
   - Subfolder renamed to "Sub renamed": the group was renamed and kept Doc B.
   - Subfolder trashed: the group and Doc B are gone (2 resources).
5. Disconnect. See the not-connected line. Result: PASSED. The NASA File shows "Not connected to Google Drive - connect in Settings." and keeps its list. Reconnecting and returning to Projects re-synced it at once ("Synced just now").

Observation: an account that can't see a folder gets a 404 when linking it, so BeBoosted says "That isn't a Google Drive folder link." That is misleading when the link is valid. A better line: "That isn't a Google Drive folder this account can open."

## Install

`.\bb install`. Result: PASSED (2026-11-04).
- Setup exited 0, and the installed `BeBoosted.exe` reports `1.1.0+40d8c53` (this includes the logo).
- The database was backed up to `%LOCALAPPDATA%\BeBoosted\backups\20261104-074900\`.
- Migration 14 applied to the live database at the first 1.1.0 install.
- When relaunched, the app shows the new logo in the rail and on the title-bar icon.
