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
- **Memory**: an encrypted place for text you use often (`Ctrl+M`)
- White, gray or black background (`Ctrl+1` / `Ctrl+2` / `Ctrl+3`)
- **English or Indonesian** interface (View > Language). English is the default.

![Table and calculator](docs/table.png)

![Memory panel](docs/memory.png)

### Number formats

The calculator, table sorting and filters accept both `1,500,000.50` and `1.500.000,50`. A single dot or comma followed by exactly three digits is read as a thousands separator, so `1.234` means 1234. For the decimal, write `1.2340`.

## Security

- The code makes no network connections.
- `.rtf` files are rebuilt from scratch when opened: only text, tables and PNG/JPEG images are kept. Embedded objects, links and templates are dropped.
- Opened files are passed to your antivirus for scanning if it supports AMSI.
- Memory and tab backups are encrypted. The installed version uses Windows DPAPI, tied to your Windows account. The portable version uses your password (AES-256, PBKDF2), and does not encrypt if you leave the password blank.
- Files you save yourself with `Ctrl+S` are **not** encrypted. Use a password manager for important passwords.

## Build it yourself

No Visual Studio needed. Run `source\build.cmd`; it uses the compiler included with .NET Framework 4.8.
