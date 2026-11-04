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

## Live check - pending (with the user, after the final review)

1. Connect, and link NASA Spaceapp 2026. Both docs appear. Result:
2. Ask a project question using a word that appears only in "Track Ideas"; it is cited. Result:
3. Go offline and Sync now. See "Couldn't reach Google Drive - showing the list from ..."; the list is kept. Result:
4. In a folder the user owns, add, rename, and remove a doc and a subfolder, syncing after each change. Result:
5. Disconnect. See the not-connected line. Result:

## Install - pending

`.\bb install` (setup exit 0; new `%LOCALAPPDATA%\BeBoosted\backups\<timestamp>\beboosted.db`). Result:
