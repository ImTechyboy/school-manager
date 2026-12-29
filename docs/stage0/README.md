# Stage 0 real-PC results

This README takes the place of the raw report files that `TASK-051` step 4 and the older entries of `DECISIONS.md` (DEC-27 and its results) say to save in `docs/stage0/`. The Stage 0 test app is `tools/Stage0` (built by `.github/workflows/stage0.yml`). Its raw report files hold the machine's details, so they are **not** stored in the repository. The results below are as given by the Product Owner (Waver), who ran the checks.

## 29 December 2026, Windows 11 laptop, HP LaserJet 1005, screen scale 125%

| Test | Result |
|---|---|
| TEST-020 | **Passed on 29 Dec: the width was measured and the small Hindi text on the 80 mm sample can be read (Product Owner's word).** The 80 mm sample printed about 71 mm wide at 125% and at 100% (target 72 mm; before the fix of TASK-091 it was 89 mm). At 150% it worked by the Product Owner's word only (no measurement). The Hindi A4 receipt was complete, both copies, about 187 of 190 mm. |
| TEST-025 | Passed: speed (search 5 ms, unpaid list 600 ms, save 14 ms, memory 132 MB), 20 starts (slowest 1.0 s), locked database, 50 of 50 sudden stops, DPAPI, Light and Dark at 125%, High Contrast, minimise, maximise and close, Hindi PDF in Edge and Chrome, Collect Fee sample at 100% and 125%, Tab order. |
| TEST-026 | Passed. The Recovery Key opened the key test copy made on the Windows 11 laptop, on the Windows 10 PC. |

TEST-023 (force-stop during "Keep saving") is still open.
