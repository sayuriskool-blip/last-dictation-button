# Last dictation button

A one-click "last dictation" button for [Handy](https://github.com/cjpais/Handy), the free dictation app, and [T3 Code](https://github.com/pingdotgg/t3code). It is a small clipboard icon on the Windows taskbar, by the clock.

One left-click brings back your newest dictation:

- **T3 Code was the last window you used and its message box is empty:** the text goes into the box. It is not sent. Your clipboard is put back right away.
- **Anything else:** the text is copied for 20 seconds, then your clipboard goes back to what it was. If you copy something else in the meantime, that stays.
- **Quit:** right-click the icon. To start it again, open `LastDictation.exe`.

It only reads Handy's history and never changes it. It never uses the internet.

Without T3 Code it still works as a 20-second copy button for Handy. Not affiliated with either app.

## Install
You need Handy and Windows 11 (Windows 10 is untested). Nothing else is downloaded: the app is built with the compiler that comes with Windows.

1. Download this repository (Code, then Download ZIP), unzip it and put the folder where it can stay.
2. Open PowerShell in that folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File install.ps1
```

`install.ps1` starts the button, shows its icon on the taskbar and makes it start when you sign in, for your Windows user only.

## Remove
1. Right-click the icon, Quit.
2. Delete `Last dictation` from the Startup folder (press Windows+R, type `shell:startup`).
3. Delete this folder.

## Limits
- It uses the dictations made on the same computer.
- Some things can't be put back on the clipboard: files that exist only inside another app (for example attachments dragged out of an email program or a zip), and special formats that work only while the app they came from still holds the clipboard. Normal text, formatted text, pictures and files are kept.
- T3 Code's message box is recognized by the app's own markup (class `composer-tiptap`, gray hint `text-placeholder`), checked against version 0.1.18 in English. If an update changes that, the button only copies; the place to fix it is `src/MessageBoxFinder.cs`.

## For developers
- Quit the button before you run `build.ps1`.
- `LastDictation.exe --check C:\some\file.txt` only looks at open T3 Code windows and writes whether the message box is recognized and empty. No text is written.
- Test options: `--db`, `--t3-exe`, `--instance`, `--seconds`.
