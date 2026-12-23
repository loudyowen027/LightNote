# LightNote

A lightweight native Windows notepad with tabs, images, tables and code colouring. One small `.exe`, no Electron, no third-party libraries.

![Code colouring](docs/code.png)

## Download

Get it from the [latest release](https://github.com/loudyowen027/LightNote/releases/latest):

| File | Use it for |
|---|---|
| `LightNote-Setup.exe` | Installing on your PC. No admin rights needed. Uninstall from Windows Settings. |
| `LightNote-Portable.zip` | Carrying on a USB drive. Extract it, then run `LightNote.exe`. |

Requires 64-bit Windows 10 or 11 with .NET Framework 4.8. The app is not digitally signed, so Windows SmartScreen may show a warning.

## Features

- **Tabs** you can drag out into a new window or drop into another one
- **Session restore**: your tabs come back after closing or a crash, including unsaved ones
- **Images**: paste them in and drag to resize
- **Tables**: insert or delete rows and columns, sort, filter and sum
- **Code colouring**, detected automatically, for JS, Python, C#, SQL, HTML and more
- **Calculator**: type `12.50*2+9.90*3=` and the result appears
- **Find and replace** (`Ctrl+F` / `Ctrl+H`), and go to line (`Ctrl+G`)
- **Reopen a closed tab** (`Ctrl+Shift+T`), even one you did not save, until you exit the app
- **Checklists** (`Ctrl+Shift+C`): click a box to tick it, Enter adds the next item
- **Search in all tabs** (`Ctrl+Shift+F`), and **rename tabs** (`F2`)
- **Version history** (File menu): up to 10 earlier versions of each open tab, at most 100 MB per tab. They open in a new tab and are deleted when the tab is closed.
- **Links**: `Ctrl`+click opens `http` and `https` addresses in your browser
- **Print** (`Ctrl+P`) or save as PDF, and **Always on top** (View menu)
- **Reduce image sizes** (Edit menu) for notes that have become too large. JPEG files stay JPEG, without their camera data.
- **Recent files**, and drag files or images from File Explorer into the window
- **Zoom** with `Ctrl` + mouse wheel, `Ctrl++`, `Ctrl+-` and `Ctrl+0`
- Word count and line number in the status bar, date and time with `F5`
- **Updates** from Help > Check for updates: the installed version downloads the new release, restarts and brings your tabs back. The portable version opens the download page.
- White, gray or black background (`Ctrl+1` / `Ctrl+2` / `Ctrl+3`)
- **English or Indonesian** interface (View > Language). English is the default.

![Table and calculator](docs/table.png)

### Number formats

The calculator, table sorting and filters accept both `1,500,000.50` and `1.500.000,50`. A single dot or comma followed by exactly three digits is read as a thousands separator, so `1.234` means 1234. For the decimal, write `1.2340`.

## Security

- The app only goes online when you click Help > Check for updates. It then contacts GitHub, and checks the SHA-256 of the installer before running it. Your notes are never sent.
- `.rtf` files are rebuilt from scratch when opened: only text, tables and PNG/JPEG images are kept. Embedded objects, links, templates and formatting such as bold are dropped. Such a file opens as a copy, so saving does not overwrite the original.
- Opened files are passed to your antivirus for scanning if it supports AMSI.
- Tab backups, earlier versions and tab names are encrypted. The installed version uses Windows DPAPI, tied to your Windows account. The portable version uses your password (AES-256, PBKDF2), and does not encrypt if you leave the password blank.
- Files you save yourself with `Ctrl+S` are **not** encrypted. Use a password manager for important passwords.

### Upgrading from 1.2 or older

The Memory feature was removed in 1.3. If you saved items there, LightNote offers to open them in a new tab. The old encrypted file is kept as `memory.dat.old` in the data folder.

## Build it yourself

No Visual Studio needed. Run `source\build.cmd`; it uses the compiler included with .NET Framework 4.8.
