# TrayHeadlines (`WinCHeadlines`)

![TrayHeadlines popup open on Windows 11](Assets/screenshot-v1.0.1.jpg)

A lightweight Windows 11 system tray RSS/Atom headline reader built with C#, .NET 10, and Windows Forms (`WinForms`), using only built-in .NET libraries (no third-party NuGet packages).

---

## Overview

`TrayHeadlines` runs quietly in the Windows notification area (system tray) and gives one-click access to the latest headlines from Windows Central without keeping a browser tab open.

- **System tray icon**: Uses the embedded `Assets\tray-logo.ico` (with a fallback to `SystemIcons.Information`) and tooltip `"Windows Central Headlines"`.
- **Dark-themed popup**: Left-clicking the tray icon opens a `360×440` borderless dark popup (`#1E1E1E` background) with a `#CE0F5F` header bar showing the feed title, last-updated time, and a **Refresh** button, plus a custom slim dark scrollbar that matches the window theme.
- **Latest 10 headlines**: Fetches and parses `https://www.windowscentral.com/feeds.xml`, sorting items newest-first and displaying up to 10 headlines with relative timestamps (`just now`, `Xm ago`, `Xh ago`, `Xd ago`, or `MMM d`).
- **Auto-refresh**: Fetches immediately on launch and refreshes automatically every **15 minutes** in the background.
- **Click-to-open**: Clicking any headline opens its `http`/`https` link in your default browser and hides the popup.
- **Offline & error fallback**:
  - If the initial fetch fails, the popup displays an inline error message and sets the timestamp to `Last updated: unavailable`.
  - If a later refresh fails, previously loaded headlines stay visible alongside a non-blocking warning banner.
- **Right-click context menu**:
  - **Refresh now** — triggers an immediate feed fetch.
  - **Open website** — opens `https://www.windowscentral.com/` in your default browser.
  - **Start with Windows** — toggles automatic launch at sign-in via the current user's `HKCU` `Run` registry key.
  - **Exit** — hides the tray icon and exits cleanly.

---

## How It Works

The project is split across four small source files plus the project configuration:

- **Entry point (`Program.cs`)**: Initializes WinForms (`ApplicationConfiguration.Initialize()`) and runs `TrayApplicationContext` directly with no main window.
- **Embedded icon & `NotifyIcon` lifecycle (`TrayApplicationContext.cs`, `TrayHeadlines.csproj`)**:
  - `TrayHeadlines.csproj` sets `Assets\tray-logo.ico` as both `<ApplicationIcon>` and an `<EmbeddedResource>`, with `<AssemblyName>WinCHeadlines</AssemblyName>`.
  - `LoadTrayIcon()` locates the manifest resource ending in `Assets.tray-logo.ico`, clones the `Icon` from the stream, and falls back to `SystemIcons.Information` if loading fails.
  - `TrayApplicationContext` manages the `NotifyIcon`, `ContextMenuStrip`, and `HeadlinesPopupForm`, hiding the tray icon and disposing all icons, controls, fonts, semaphores, and cancellation tokens on exit.
- **RSS/Atom fetching, parsing & fallback (`FeedService.cs`)**:
  - Uses a shared static `HttpClient` configured with `AutomaticDecompression = DecompressionMethods.All`, a 10-second timeout, a browser-like `User-Agent`, and an `Accept` header for RSS/XML.
  - Parses the XML with `System.Xml.Linq` (`XDocument.Parse`), auto-detecting Atom (`<feed>`) vs. RSS (`<channel>`/`<item>`), extracting titles, links (preferring `rel="alternate"` in Atom), and publish dates (including common RFC 822 timezone abbreviations such as `EST`, `PST`, `GMT`, and `UTC`).
  - Catches HTTP, timeout, network, URI, and XML errors and returns an empty list so `HeadlinesPopupForm` can show an offline/error state without crashing.
- **Background timer & UI-thread marshaling (`TrayApplicationContext.cs`, `HeadlinesPopupForm.cs`)**:
  - `RunBackgroundRefreshLoopAsync` runs an initial fetch and then polls every 15 minutes using `PeriodicTimer`, guarded by a `SemaphoreSlim(1, 1)` (`_refreshGate`) to prevent overlapping refreshes and cancelled cleanly via `_shutdownCts`.
  - `HeadlinesPopupForm` creates its Win32 handle on the UI thread during construction (`_ = Handle;`), and `SetLoading` / `UpdateHeadlines` check `InvokeRequired` and marshal updates onto the UI thread via `BeginInvoke`.
- **Popup positioning, scrolling & auto-hide (`HeadlinesPopupForm.cs`, `TrayApplicationContext.cs`)**:
  - `ShowAtBottomRight()` places the `TopMost`, `ShowInTaskbar = false` popup in the bottom-right corner of the cursor's current display `WorkingArea` with a 12 px edge margin.
  - Headlines render inside a clipped viewport paired with a custom `SlimScrollBar` (8 px dark track with a 6 px rounded pill thumb supporting mouse-wheel scrolling, track clicking, and thumb dragging, hidden automatically when all items fit).
  - Losing focus triggers `OnDeactivate`, which hides the popup and records a tick timestamp. A `250 ms` toggle debounce (`ToggleDebounceMs`) ensures clicking the tray icon while the popup is open closes it rather than immediately reopening it.
- **Browser launch (`HeadlinesPopupForm.cs`, `TrayApplicationContext.cs`)**:
  - Headline clicks validate that the URL is an absolute `http` or `https` URI before calling `Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })` and hiding the popup. **Open website** uses the same `UseShellExecute = true` call.
- **Start with Windows (`TrayApplicationContext.cs`)**:
  - Reads and updates `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` under the value name `WinCHeadlines`, writing the quoted executable path (`Environment.ProcessPath ?? Application.ExecutablePath`) when enabled and deleting the value when disabled. The menu checkmark is synchronized whenever the context menu opens.

---

## Requirements

- **Running prebuilt binaries**: Windows 11 (x64). No separate .NET runtime installation is required when using the self-contained single-file publish.
- **Building from source**: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows with `net10.0-windows` / Windows Forms (`UseWindowsForms`) desktop support.

---

## Self-Building & Single-File Publish

From the repository root:

```powershell
# 1. Restore dependencies
dotnet restore

# 2. Build (Debug or Release)
dotnet build -c Release

# 3. Publish a self-contained single-file executable for Windows x64
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false
```

The published executable is written to:

```text
bin\Release\net10.0-windows\win-x64\publish\WinCHeadlines.exe
```

**Notes on the single-file publish:**
- `--self-contained true` bundles the .NET 10 runtime inside `WinCHeadlines.exe`, so target Windows 11 PCs do not need .NET 10 installed.
- `-p:IncludeNativeLibrariesForSelfExtract=true` embeds native runtime libraries in the single executable and extracts them to a local temporary cache on startup.
- `-p:EnableCompressionInSingleFile=true` compresses bundled assemblies to keep the binary smaller, and `-p:DebugType=none -p:DebugSymbols=false` omits `.pdb` debug symbols.

---

## Running & Windows 11 Notes

- **SmartScreen warning on first launch**: Because self-built binaries are unsigned, Windows Defender SmartScreen may display *"Windows protected your PC"* on first run. Select **More info** -> **Run anyway**. If the file was downloaded or copied from another machine, you may also right-click `WinCHeadlines.exe` -> **Properties** -> check **Unblock** -> **Apply**.
- **Hidden icons (`^`) overflow menu**: Windows 11 places newly launched system tray apps inside the hidden icons overflow (`^`) by default. To pin the icon directly on the taskbar, drag it out of the overflow flyout onto the taskbar, or enable it under **Settings -> Personalization -> Taskbar -> Other system tray icons**.
- **Background memory footprint**: Because the app hosts a self-contained .NET 10 WinForms runtime with a persistent hidden popup form, expect a modest steady-state memory footprint (typically a few tens of MBs in Task Manager) and near-zero CPU usage while idle between 15-minute feed refreshes.
- **Optional SHA-256 verification**: To generate or verify a checksum for a published binary in PowerShell:

```powershell
Get-FileHash .\bin\Release\net10.0-windows\win-x64\publish\WinCHeadlines.exe -Algorithm SHA256
```

---

## Customization & Repo Hygiene

- **Changing the feed URL**: The RSS/Atom feed URL is defined by `FeedService.FeedUrl` in `FeedService.cs` (alongside `MaxItems = 10` and `RequestTimeout`). If adapting the app for another publication, you may also want to update:
  - `WebsiteUrl`, `StartupRegistryValueName`, `RefreshInterval`, and the tray tooltip in `TrayApplicationContext.cs`
  - The header title (`"Windows Central"`) and color palette (`#1E1E1E`, `#CE0F5F`) in `HeadlinesPopupForm.cs`
  - The icon file at `Assets\tray-logo.ico`
- **Keep build outputs out of Git**: Use a `.gitignore` file to exclude `bin/`, `obj/`, user-specific IDE files (e.g., `.vs/`), and any local scratch files before committing or pushing.
- **Do not commit secrets or signing keys**: Never check code-signing certificates (`.pfx`, `.p12`), signing passwords, or private tokens into the repository.
- **Logo & trademark rights**: `Assets\tray-logo.ico` and references to *Windows Central* are not covered by the MIT License. Before redistributing modified binaries or publishing a public fork, replace the icon and branding with your own assets unless you have permission to use them.

---

## License

The source code in this repository is licensed under the [MIT License](LICENSE). Third-party trademarks, names, and brand assets (including *Windows Central* branding and `Assets\tray-logo.ico`) remain the property of their respective owners.
