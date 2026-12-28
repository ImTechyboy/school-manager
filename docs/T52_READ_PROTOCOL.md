# Realtime T-52: reading the punch log (DEC-124, TASK-077)

This is what the reader may send and how it checks the replies. Reading is described in sections A to E, and the machine clock in section F. It was seen working on the Product Owner's own machine over the school network. It is not an official protocol. The machine's address, any person's data and the commands about users, rights or Reset Admin are NOT in this file.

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

## F. Machine clock: read and set (TASK-082, DEC-129)
Same framing and checksum rules as above. Seen working on the Product Owner's machine (Tested), except where marked. The time in each frame is 4 bytes, seconds since 2000-01-01 00:00:00, machine local time, little-endian.

| Action | Request | Reply |
|---|---|---|
| Read clock | `55 AA 01 00 79 19 0E 01 04 00 00 00 00 00 A5 01` | acknowledgement, a 10-byte time frame (`A5 5A 01 00`, time, checksum), status |
| Pause | `55 AA 01 00 79 19 0B 01 00 00 00 00 00 00 9E 01` | acknowledgement, status |
| Set clock, part 1 | `55 AA 01 00 79 19 0F 01 04 00 00 00 00 00 A6 01` | acknowledgement only |
| Set clock, part 2 | `5A A5 01 00`, time, checksum (10 bytes) | status |
| Resume | `55 AA 01 00 79 19 0C 01 00 00 00 00 00 00 9F 01` | acknowledgement, status |

- **Test connection (TASK-082 shows the machine time):** open (B1, B2), read clock, close. No pause is needed to read.
- **Set the clock (Fix Clock):** open (B1, B2), pause, part 1, wait for its acknowledgement, part 2, wait for its status, resume, read the clock again and show the new difference. Never send part 2 without the acknowledgement of part 1.
- That `0x010B` is pause and `0x010C` is resume is Assumed; the clock commands themselves were Tested. Resuming sometimes worked only after reconnecting: if the resume gets no reply, close, reconnect, open again and send resume once more, then tell the person plainly if it still fails.
- Time frame example (invented time): `A5 5A 01 00 8C 68 C4 32 EA 02` is 2026-12-28 00:23:40. Part 2 example: `5A A5 01 00 EA 67 C4 32 47 03` is 2026-12-28 00:20:58.
- Test connection and Fix Clock are for the Principal and the Admin only (UI-29, the row "Machines and shifts" in ARCHITECTURE.md section 8). Setting the clock needs a confirm step that shows both times first. (DEC-129 is about the timer that reads punches, not about these screens.)
- Still forbidden: any command not listed in B, C and F; and never any command that erases data, changes users or rights, or any DLL of the maker. TASK-083 (Reset Admin) is not described in this public file.
