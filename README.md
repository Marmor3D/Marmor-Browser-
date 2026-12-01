<p align="center">
  <img src="Marmor/logo.png" width="96" alt="Marmor logo">
</p>

<h1 align="center">Marmor</h1>

<p align="center">
  A tiny, dark, privacy-focused web browser for Windows.<br>
  Built with C#, WinForms and Microsoft Edge WebView2.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows-0078D6?logo=windows" alt="Windows">
  <img src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet" alt=".NET 11">
  <img src="https://img.shields.io/badge/engine-WebView2-0F7B0F" alt="WebView2">
  <img src="https://img.shields.io/badge/version-1.0.0-orange" alt="Version 1.0.0">
</p>

---

<!-- Add a screenshot here, e.g.: ![Marmor screenshot](docs/screenshot.png) -->

## ✨ Features

- **One-row interface.** Navigation, address bar, tabs and window buttons all live in a single 38 px title bar, so the page gets the most room.
- **Built-in ad & tracker blocker.** Uses the [StevenBlack hosts list](https://github.com/StevenBlack/hosts) (~80k domains, downloaded on first run) plus a pop-up blocker. The shield icon shows how many requests were blocked on the page; click it to allow ads on that site.
- **VPN / proxy mode.** Routes every tab through a SOCKS5 or HTTP proxy (Tor, Mullvad SOCKS5, your own server…). DNS is resolved through the proxy and WebRTC leaks are blocked. Click the `VPN` pill to set it up.
- **Password manager.** Passwords are stored in a vault encrypted with Windows DPAPI (tied to your Windows account). Autofill on HTTPS sites, and Marmor offers to save new logins.
- **Import from Brave or Chrome.** One-time import of passwords and bookmarks, or import passwords from a CSV export.
- **Private search by default.** DuckDuckGo out of the box; switch to Google, Bing or Startpage under *Menu → Search engine*.
- **Light on memory.** Shared engine across tabs, at most 4 renderer processes, and background tabs go to sleep after 5 minutes (they wake up when you click them).
- **GPU-accelerated.** GPU rasterization, zero-copy and hardware video decoding.
- **Standalone.** No Chrome or Brave needed; Marmor runs on the WebView2 engine that ships with Windows.

## 📥 Download

Grab the latest `Marmor.exe` from the [Releases](../../releases) page.

**Requirements**
- Windows 10 or 11 (64-bit)
- [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already installed on most Windows 10/11 PCs)

## ⌨️ Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+T` | New tab |
| `Ctrl+W` / `Ctrl+F4` | Close tab |
| `Ctrl+Shift+T` | Reopen closed tab |
| `Ctrl+L` / `Alt+D` / `F6` | Focus address bar |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Ctrl+1` … `Ctrl+9` | Jump to tab |
| `Ctrl+D` | Bookmark page |
| `F5` / `Ctrl+R` | Reload |
| `Alt+←` / `Alt+→` | Back / forward |
| `F11` | Fullscreen |
| `Shift+Esc` | Task manager (memory per tab) |
| `Ctrl+Shift+Del` | Clear browsing data |

## 🔑 Importing passwords

*Menu → Import → From Brave / From Google Chrome* copies your passwords and bookmarks.

Newer versions of Chrome and Brave lock some passwords with app-bound encryption. If those don't come over:
1. Export a CSV from `chrome://password-manager/settings` or `brave://password-manager/settings`.
2. In Marmor, go to *Menu → Import → Passwords from CSV*.
3. Delete the CSV afterwards, since it contains your passwords in plain text.

## 📁 Where your data lives

Everything is stored locally in `%LOCALAPPDATA%\Marmor\`:

| File | What it is |
|---|---|
| `settings.json` | Settings and bookmarks |
| `vault.bin` | Saved passwords (DPAPI-encrypted) |
| `blocklist.txt` | Cached ad/tracker list |
| `Profile\` | WebView2 browser profile (cookies, cache, history) |
| `crash.log` | Error log, if something goes wrong |

## 🛠️ Building from source

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
git clone https://github.com/<your-username>/marmor.git
cd marmor/Marmor
dotnet publish -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o ..\dist
```

The finished `Marmor.exe` ends up in `dist\`.

### Project structure

```
Marmor/
├── Program.cs         # Entry point and crash logging
├── MainForm.cs        # Main window, tabs, navigation, shortcuts
├── TopBar.cs          # The one-row title bar and info bar
├── AdBlocker.cs       # Domain-based ad/tracker blocking
├── BrowserImport.cs   # Brave / Chrome / CSV import
├── Vault.cs           # Encrypted password storage
├── Settings.cs        # Settings and bookmarks (JSON)
├── Dialogs.cs         # VPN and password manager windows
├── Pages.cs           # Built-in pages
└── Theme.cs           # Dark theme, colors and fonts
```

## ⚠️ Note on the "VPN"

Marmor's VPN mode is a **proxy** setting. It only covers traffic inside Marmor, and it's only as private as the proxy you point it at. It does not create a VPN connection by itself.

## 📄 License

Released under the [MIT License](LICENSE).
