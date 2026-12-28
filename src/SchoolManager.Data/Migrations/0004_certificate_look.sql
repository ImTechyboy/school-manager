-- How the certificates look (DEC-121, TASK-081). A school made before this script has no rows yet, so it gets
-- them here: the standard design, no letterhead, and the usual space for a header and a footer. A new school
-- already has the rows (FirstRunRows) and keeps them.
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('certificates.design', 'STANDARD', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('certificates.letterhead_id', '', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('certificates.letterhead_top_mm', '40', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('certificates.letterhead_bottom_mm', '25', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
