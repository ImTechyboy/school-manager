# Stage 0 test app

This app checks that the technology works before any real feature is built. All its data is made up.

Run it on **both** PCs:

1. the Windows 10 virtual machine (UTM on the Mac), and
2. the Windows 11 PC, with the HP LaserJet 1005 connected. First check that the printer prints a Windows test page.

**Speed in the virtual machine does not count.** It only shows that things work. Only the Windows 11 PC gives real speed figures.

## Start it

1. Copy the zip to the PC and unzip it (right-click > Extract All). Nothing needs to be installed.
2. Open the folder and double-click `SchoolManager.Stage0.exe`.
3. If Windows says "Windows protected your PC", click **More info**, then **Run anyway**. The app is not signed yet.
4. If it does not start on Windows 10, stop there. Send the exact message you see.

## Run the speed check first

Open the app fresh and press **Run** on **Speed** (the last row) before any other check, so that other checks do not add to its memory figure. If you have already run other checks, close the app, open it again and run Speed.

## Work down the list

- In the virtual machine, check that **This PC is the virtual machine** is ticked at the top. On the Windows 11 PC it must not be.
- Press **Run** on the automatic rows. Wait for one to finish before the next. Some take several minutes, and much longer in the virtual machine.
- For the other rows, do what the row says, then answer **Yes**, **No** or **Not tested**. Add a note if something looks wrong. Do not type any names.
- Results are kept when you close the app or the PC stops.

## Force-stop test (virtual machine only)

Do this 3 times.

1. Press **Keep saving**. Wait until the top of the window shows "Receipt ... is saved".
2. **Write down the last receipt number you see.**
3. Force-stop the virtual machine in UTM (the Stop button, then force stop). Do not shut Windows down normally.
4. Start the virtual machine and open the app again.
5. Type the number you wrote down, and press **Check after restart**.
6. Only then press **Keep saving** for the next round.

**Always press "Check after restart" BEFORE "Keep saving".** "Keep saving" stops at 200,000 receipts. The next time it is pressed after that, it wipes the data and starts again, and the receipts you wanted to check are gone.

## Recovery Key test (needs both PCs)

1. On the first PC, press **Save key test** and choose a USB stick. Write down the code that appears. It is not saved anywhere.
2. Take the USB stick to the second PC. Type the code into the box, press **Open key test** and choose the USB stick.
3. The result appears on the second PC.

## Printing and looks

- **Hindi A4:** choose the HP LaserJet 1005 at the top, press **Print**, and check the page at true size.
- **A4 as PDF:** press **Save PDF**, then open the file in two viewers, for example Edge and Chrome.
- **80mm sample:** press **Print 80mm** on A4 paper. Measure the printed width with a ruler. It must be 72 mm. A real 80mm printer is tested later.
- **Collect Fee sample:** check it in Light and Dark, at 100% and 125% scaling, and with High Contrast on. After changing the scaling, close the app and open it again.

## Send back the reports

Press **Show report** on each PC. It opens the folder with the report picked out:

- `stage0-report-windows-10.txt` from the virtual machine
- `stage0-report-windows-11.txt` from the Windows 11 PC

Send both files. They hold the Windows version, memory, processor, screen scaling, printer driver name and every result. They hold no personal details.
