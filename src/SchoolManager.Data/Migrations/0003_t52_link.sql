-- The direct link to the Realtime T-52 (DEC-124, TASK-078 part 1). Flags are kept as the machine gave them. There is no status
-- column on a punch: whether a date is bad is decided each time a day is worked out. A machine's link is off until the Principal
-- turns it on. `adapter_code` has no list of values, so REALTIME_T52_LAN needs no change to it.
ALTER TABLE raw_punches ADD COLUMN machine_flags TEXT;
ALTER TABLE attendance_machine ADD COLUMN machine_number INTEGER NOT NULL DEFAULT 1 CHECK (machine_number BETWEEN 1 AND 65535);
ALTER TABLE attendance_machine ADD COLUMN check_minutes INTEGER NOT NULL DEFAULT 5 CHECK (check_minutes BETWEEN 1 AND 60);
ALTER TABLE attendance_machine ADD COLUMN link_on INTEGER NOT NULL DEFAULT 0 CHECK (link_on IN (0,1));
ALTER TABLE attendance_machine ADD COLUMN last_read_ok_at TEXT;
ALTER TABLE attendance_machine ADD COLUMN last_error TEXT;
ALTER TABLE attendance_machine ADD COLUMN last_record_count INTEGER CHECK (last_record_count >= 0);

-- Punches before this day are bad dates. A school made before this script gets the default; a new school has it from FirstRunRows.
INSERT OR IGNORE INTO app_setting (key, value, updated_at, updated_by)
VALUES ('attendance.first_valid_date', '2020-01-01', strftime('%Y-%m-%dT%H:%M:%SZ', 'now'), 1);
