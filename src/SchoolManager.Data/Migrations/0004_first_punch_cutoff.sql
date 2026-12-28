-- Minutes after the shift start when a first punch waits for the Principal (DEC-124, TASK-086). Empty means it is off, which is
-- how every school made before this script behaves. A new school already has the row (FirstRunRows) and keeps it.
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('attendance.first_punch_cutoff_minutes', '', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
