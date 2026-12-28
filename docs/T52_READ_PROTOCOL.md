# Realtime T-52: reading the punch log (DEC-124, TASK-077)

This is what the reader may send and how it checks the replies. Only reading is described here. It was seen working on the Product Owner's own machine over the school network. It is not an official protocol. The machine's address, any person's data and the commands that change the machine are NOT in this file.

Labels: **Tested** = seen working. **Assumed** = fits what was seen. All numbers are little-endian. Every checksum is the sum of all earlier bytes of that frame, modulo 65536.

## A. Request frame (16 bytes)
| Bytes | Content |
|---|---|
| 0-5 | `55 AA 01 00 79 19` (fixed in everything seen; bytes 2-3 are probably the machine number) |
| 6-7 | Command |
| 8-11 | Value |
| 12-13 | Argument |
| 14-15 | Checksum |

## B. Read sequence (Tested)
One TCP connection (the maker's default port is set on the Machines tab). Wait for each reply before the next request.
1. `55 AA 01 00 79 19 52 00 00 00 00 00 00 00 E4 01` open, argument 0
2. `55 AA 01 00 79 19 52 00 00 00 00 00 01 00 E5 01` open, argument 1
3. `55 AA 01 00 79 19 07 01 00 00 00 00 00 00 9A 01` ask for the log

Then close. The meaning of steps 1 and 2 is Assumed. No login or encryption was seen. These three requests and the fallback in C are the only requests the reader may build.

## C. Reply frames
| Frame | Length | Layout |
|---|---|---|
| Acknowledgement | 8 | `5A A5 01 00 01 00`, checksum |
| Status | 14 | `AA 55 01 00 00 00`, result (2 bytes, 1 = OK), value (4 bytes), checksum |
| Record block | 4 + 12 x count + 2 | `5A A5 01 00`, records, checksum |
- Steps 1 and 2 return an acknowledgement and a status. Step 3 for 59 records returned: acknowledgement, status, status, record block, status. The status value is the record count.
- TCP can split or join frames anywhere: collect bytes and parse by length and checksum.
- The acknowledgement and the record block start with the same bytes; use the count to work out the block length.
- Count 0: expect no block (not tested).
- Fallback (not exercised): if step 3 returns only the count, send command `0x0107`, value = count, argument = 1, once, only after the count reply is complete and no byte has come for 2 seconds.

## D. Record (12 bytes)
| Bytes | Meaning | Status |
|---|---|---|
| 0-3 | seconds since 2000-01-01 00:00:00, machine local time, no time zone | Tested |
| 4-7 | enroll number (the machine user ID) | fits all records |
| 8-11 | flag; seen as `01 00 00 90` or `01 00 00 00`; meaning unknown | keep as it is |

## E. Failure rules and data problems
- Accept a read only if count, length and every checksum agree. Otherwise save nothing and try again at the next check.
- Seen in a real log: many records with a reset clock date, exact repeats (same person, same second, sometimes another flag), and punches a few seconds apart. Reading does not remove punches from the machine; every read returns all stored records. The machine does not announce punches.
- The reader is strict (DEC-125 ruling for PR 142): all status replies of one read must carry the same record count, and a block or a later status after a count of zero is refused. **Check on the real machine** (TASK-084): do all statuses carry the same count? If not, the Planner rules a relaxation.
- Use only invented data in tests and logs.
