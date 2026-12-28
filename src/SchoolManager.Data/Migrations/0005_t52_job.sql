-- The timer job of the direct link (DEC-124, TASK-078 part 2). `failed_reads` counts the failed reads in a row, for the banner after 3
-- (it goes back to 0 at the next good read, and when the Principal switches the link on). `last_warning` holds a drop in the record count.
ALTER TABLE attendance_machine ADD COLUMN failed_reads INTEGER NOT NULL DEFAULT 0 CHECK (failed_reads >= 0);
ALTER TABLE attendance_machine ADD COLUMN last_warning TEXT;
