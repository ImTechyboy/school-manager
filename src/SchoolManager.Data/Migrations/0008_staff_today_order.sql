-- How the first rows of "Staff today" on Home are put (DEC-124, TASK-085). A school made before this script has no row yet, so it
-- gets one here, set to "Problems first". A new school already has the row (FirstRunRows) and keeps it.
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('home.staff_today_order', 'PROBLEMS_FIRST', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
