-- Minutes after the shift start when a first punch waits for the Principal (DEC-124, TASK-086). Empty means it is off, which is
-- how every school made before this script behaves. A new school already has the row (FirstRunRows) and keeps it.
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('attendance.first_punch_cutoff_minutes', '', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);

-- BUG-453: a hand mark by the Principal stays a decision when the account gets another role later. The role is written when
-- the day is marked. Old marks take the role the account has now, the best that can be known.
ALTER TABLE daily_staff_attendance ADD COLUMN marked_by_principal INTEGER NOT NULL DEFAULT 0 CHECK (marked_by_principal IN (0,1));

UPDATE daily_staff_attendance SET marked_by_principal = COALESCE(
    (SELECT u.role = 'PRINCIPAL' FROM app_user u WHERE u.id = COALESCE(daily_staff_attendance.updated_by, daily_staff_attendance.created_by)), 0)
WHERE source = 'MANUAL';
