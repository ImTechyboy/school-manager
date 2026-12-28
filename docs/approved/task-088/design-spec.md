# Upright student ID card: design spec

Source: the pictures in this folder (renders made with a script; no app code written). Written for the Planner. Not a ticket.

## What the Product Owner decided
- A **House** field on the student. The school defines its houses once (name + colour); each student gets one. Cards print in the house colour and carry the house name in words (works in black and white).
- Schools without houses use one school colour.
- Each school picks its own card style and colour in settings. The Product Owner confirmed: all three styles are offered, and the school picks both style and colour.
- the Product Owner confirmed: ship all three styles. the Product Owner decided the address: a separate short ID card address field (see Long-name rules).

## Card and page
- CR80 size, upright: 54 x 85.6 mm (trim), corner radius 3.2 mm. 9 per A4 page, 3 across x 3 down (with a 4 mm gap between cards: 170 x 264.8 mm, decided in DEC-125; cut marks outside the cards).
- Bleed: fills (header, bottom strip, side stripe) run 2 mm past the cut line. Pictures show the trimmed card only.
- Safe margin: no text, logo or photo closer than 3 mm to the trim edge (3.2 mm recommended by card printers).
- Lanyard slot: 14.7 x 3.2 mm pill, centred, top edge 5 mm from the card top. Keep-out: the top 13.3 mm, 24.9 mm wide, centred. Nothing but plain colour or background there. The slot is not punched by the A4 print; draw a faint marker or leave it to the printer.
- Sources: Instantcard layout page (size, bleed, slot, keep-out), HID Fargo card design guide (sans-serif, one or two fonts, large photo, allow for the punch).

## Type
- Font: **Inter** (Regular, SemiBold, Bold), SIL OFL, already in `src/SchoolManager.Desktop/Fonts`. It must also be added to the Printing project (it only has Noto Sans now). Devanagari: Noto Sans Devanagari, as today.
- Minimum text size 6 pt (about 2.1 mm).
- Sizes: school name 7.5 pt bold (min 6.25); student name 12 pt bold (shrinks to 7.5 pt for long names, then 2 lines); class chip 7.5 pt semibold; labels 6 pt regular grey #60666F; values 7.5 pt semibold (#181C24); house/footer strip text 7 pt bold, letter-spaced, caps.
- Text colour #181C24 for body. School name in the header is white, or #1C1E26 on yellow and orange.

## Photo
- Ratio 3:4. Style 1 and 3: 21 x 28 mm, 0.3 mm frame in the colour. Style 2: round, 24.4 mm across, white ring and thin accent ring. The photo shrinks in steps (down to about 20.5 mm tall) when a long name, class or parent name needs the room.
- The pictures use a drawn student illustration (boy or girl). The app prints the real photo; with no photo, print an empty frame or a neutral silhouette.

## What each style shows (all use only details the app already stores)
Common: school logo and name, student name, class chip, Adm. no., Parent, Phone (guardian phone).
- **Style 1, Band header:** colour header 0-23.4 mm with logo (left) and school name (right) below the slot area; 1 mm accent line; centred photo; name; class chip; three label/value rows; colour strip at the bottom (3.4 mm). With houses: strip grows to 6.4 mm and carries the house name. Session year (requested by coordinator, not yet drawn): put it in the strip, e.g. `RED HOUSE · 2026-27` or `SESSION 2026-27` without houses; the strip grows to 6.4 mm, so the photo shrinks about 2.5 mm.
- **Style 2, Round photo:** deep curved header, round photo overlapping the curve, details in the lower half, solid footer band (7.2 mm) with school phone and session year. House name goes in the footer band (not drawn).
- **Style 3, Side stripe:** 6.4 mm colour stripe + 0.9 mm accent line down the left, logo and school name at top, photo left with Adm. no. and session year to its right, then name, class chip, Parent, Phone. Bottom strip 3.4 mm. House name goes in the bottom strip (not drawn).

## Long-name rules
- School name: balanced line breaks, up to 2 lines (3 in Style 3).
- Student name: 12 pt, balanced onto 2 lines if needed, shrinks to 7.5 pt.
- Parent name: one line, shrinks to 6.25 pt; if still too long, wraps to 2 lines at the normal size. Labels share the baseline of the first value line.
- Layout re-flows: if the content would reach the bottom strip, the photo is made smaller.
- Tested: "Priyadarshini Venkataraman-Subramaniam", "Rameshwar Prasad Venkataraman", "Harbourview Heights Senior Secondary School", class "Class 10 Science A". Typical case: "Aarav Sharma", "Class 8 B", "Lakeview Public School".
- Address: decided by the Product Owner. A separate short **ID card address** on the student (the student's home address, not the school's), filled at admission, prefilled from the full address and shortened by hand when too long; the full address stays unchanged in the software. **Limit: 28 characters, one line** (the form shows a counter and refuses more; Style 3 would take 33, but one limit keeps it simple). Printed as a fourth row "Address" under Phone at 7.5 pt; Style 3 prints it full width without a label. Cost: any address row takes about 4 mm, so the photo is 25 mm tall in Style 1 (was 28), 26.5 mm in Style 3 (was 28) and 21.6 mm across in Style 2 (was 24.4); long names can shrink it further, as before. Longer addresses would need 2 lines and cost another 3 mm of photo (60 characters: Style 1 22 mm, Style 3 23.5 mm, Style 2 18 mm). Round photo footer (Style 2): 8.4 mm band with `Phone 0141 234 5678 | 2026-27`, divider between the two. The school's own address stays off the card.

## Colours
Each colour is a set: main colour (header, strip, photo frame, blazer tint), tint (class chip background and photo backdrop), accent (thin line under the header). Class-chip text uses the main colour (the dark accent for yellow and orange).

### School colours (10)
| # | Name | Main | Tint | Accent |
|---|------|------|------|--------|
| 1 | Navy & gold | #163268 | #E5EBF7 | #E2A820 |
| 2 | Maroon & gold | #781A2E | #F9E9EB | #D6A028 |
| 3 | Forest green & saffron | #125836 | #E2F1E8 | #E88A18 |
| 4 | Teal & coral | #085C6A | #DEF0F3 | #EC6A54 |
| 5 | Purple & amber | #502A80 | #EDE7F7 | #F0B01E |
| 6 | Burnt orange & navy | #B44A0C | #FDEEE0 | #1A2C5C |
| 7 | Royal blue & orange | #1C54B8 | #E4EDFC | #F0821E |
| 8 | Crimson & navy | #AC1A28 | #FBE8EA | #182C5C |
| 9 | Charcoal & gold | #2C303A | #ECEEF2 | #DEA824 |
| 10 | Plum & saffron | #8E1C5C | #F9E8F2 | #EC961C |

### House colours (6), white text unless stated
| House | Main | Tint | Dark line | Header text |
|-------|------|------|-----------|-------------|
| Red | #C81E22 | #FDE8E8 | #780E14 | white |
| Green | #188C42 | #E2F5E8 | #0A5426 | white |
| Blue | #1E5CCD | #E4EEFC | #0E3480 | white |
| Yellow | #FAC818 | #FFF7D6 | #785800 | dark #1C1E26 |
| Orange | #F48018 | #FEEFE0 | #8C3C00 | dark #1C1E26 |
| Purple | #7434AA | #F0E8FA | #42186C | white |

Rules: a school that uses houses chooses a style and its houses' colours; the card takes the main colour from the student's house, and prints the house name in words in the bottom strip or footer. A school without houses chooses one of the 10 school colours (only these 10; a school's own colour is not offered, DEC-125). Every card must stay readable in black and white: colour is never the only way to tell houses apart.

## Files
- `pro-styles-side-by-side.png`, `pro-style-1-large.png` to `-3-large.png`: the three styles.
- `pro-10-colours-on-style-1.png`, `pro-colours-on-style-1.png` (first six): school colours.
- `pro-house-colours-bold.png`, `pro-house-long-names-test.png`: house colours.
- `pro-styles-with-address.png` (typical) and `pro-styles-with-address-long-test.png` (worst case): the address row on all three styles.
- `pro-styles-long-names-test.png`, `pro-lanyard-true-size.png`.
- Earlier rounds: `upright-options/`, and the landscape designs A and B in the top folder.

## Export PDFs for printers (the Product Owner: offer both, A4 is the default)
- Export by class, house or the whole school: one PDF per class (or a zip of them). Same permission as other exports, and logged.
- **Mode 1, A4 sheets (default):** A4 portrait, 9 upright cards per page, 3 across x 3 down (162 x 256.8 mm), centred on the page. Cut marks in the margin, outside the cards (about 4 mm long, 1 mm clear of the trim, hairline black). Fills run 2 mm past the cut line, so the gap needs 4 mm between rows and columns for the overlap, or a visible cutting guide: the Planner and Coder choose; with a 4 mm gap, 3 x 3 = 170 x 264.8 mm still fits A4. Fonts embedded.
- **Mode 2, card-size pages:** each page is one card at 54 x 85.6 mm trim plus 2 mm bleed on every side (page 58 x 89.6 mm), trim marks outside the bleed, slot position marked on a non-printing layer or a thin crop mark so it is not printed on the card. Order: by class, then admission number.
- Both modes: 300 dpi or better for photos, colours in RGB (the app can't make CMYK; tell the printer), house name and school colour per student as designed.
- Optional, not agreed yet: an Excel/CSV list with a photo-file column and a photo folder named by admission number, for vendors who use their own design software.
