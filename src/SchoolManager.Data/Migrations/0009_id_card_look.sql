-- How the ID cards look (DEC-125, TASK-088). A school made before this script has no rows yet, so it gets them
-- here: a band header, the first colour, and no house colours. A new school already has the rows (FirstRunRows).
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('idcards.style', 'BAND', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('idcards.colour', '1', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('idcards.use_houses', 'OFF', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
