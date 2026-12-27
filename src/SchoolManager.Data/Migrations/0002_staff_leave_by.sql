-- Who may record staff leave (Issue 107, DEC-112). A school made before this script has no row yet, so
-- it gets one here, set to "Principal only". A new school already has the row (FirstRunRows) and keeps it.
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('staff.leave_by', 'PRINCIPAL', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
