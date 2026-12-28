-- Houses and the short address for the ID card (DEC-125, TASK-087).
-- A school defines its houses once: a name and one of six colours. A house is never deleted, only made inactive.
CREATE TABLE house (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL CHECK (length(trim(name)) > 0),
  colour TEXT NOT NULL CHECK (colour IN ('RED','GREEN','BLUE','YELLOW','ORANGE','PURPLE')),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_house_name ON house(name COLLATE NOCASE);

-- A student has at most one house. The card address is at most 28 characters (the program checks it); by_hand
-- is 1 once a user has typed it, and check is 1 until a user saves it by hand.
ALTER TABLE student ADD COLUMN house_id INTEGER REFERENCES house(id) ON DELETE RESTRICT;
ALTER TABLE student ADD COLUMN id_card_address TEXT NOT NULL DEFAULT '';
ALTER TABLE student ADD COLUMN id_card_address_by_hand INTEGER NOT NULL DEFAULT 0 CHECK (id_card_address_by_hand IN (0,1));
ALTER TABLE student ADD COLUMN id_card_address_check INTEGER NOT NULL DEFAULT 0 CHECK (id_card_address_check IN (0,1));
CREATE INDEX ix_student_house_id ON student(house_id);

-- Every student already saved gets the full address cut at the end of a word within 28 characters, and is marked
-- "check" until a user saves the box by hand. An address with no space in its first 28 characters is cut at 28.
-- The program cuts the same way (IdCardAddress.Cut).
UPDATE student SET
  id_card_address = CASE
    WHEN length(trim(address)) <= 28 THEN trim(address)
    WHEN substr(trim(address), 29, 1) = ' ' THEN rtrim(substr(trim(address), 1, 28))
    ELSE coalesce(
      (WITH RECURSIVE p(n) AS (
         SELECT 28
         UNION ALL
         SELECT n - 1 FROM p WHERE n > 1 AND substr(trim(student.address), n, 1) <> ' ')
       SELECT CASE WHEN min(n) > 1 AND substr(trim(student.address), min(n), 1) = ' '
                   THEN rtrim(substr(trim(student.address), 1, min(n) - 1)) END FROM p),
      substr(trim(address), 1, 28))
  END,
  id_card_address_check = 1;
