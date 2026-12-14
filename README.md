<p align="center">
  <img src="UI/mark.png" width="86" alt="WebX metallic X">
</p>

<h1 align="center">WebX</h1>

<p align="center">
  A Windows browser with a batch download manager, private windows, per-site permissions and a live audio booster.
</p>

<p align="center">
  <a href="https://github.com/nothoov/WebX/releases"><strong>Published releases for Windows x64</strong></a> ·
  <a href="https://discord.gg/89YeTh3zgB">Discord support</a> ·
  <a href="https://github.com/nothoov/WebX/issues">Report an issue</a>
</p>

![WebX new tab with a mountain lake wallpaper and shortcut tiles](Art/Preview.png)

## Get started

This source tree builds **WebX 0.2.3**. [Download the Windows x64 ZIP](https://github.com/nothoov/WebX/releases/download/v0.2.3/WebX-v0.2.3-Windows-x64.zip) or [get the source](https://github.com/nothoov/WebX/releases/download/v0.2.3/WebX-v0.2.3-Source.zip).

1. Use the **Windows x64** ZIP to run WebX, or build from this source folder using the steps below.
2. Extract the entire ZIP and keep the `Licenses` folder with `WebX.exe`.
3. Open **WebX.exe**. Use the four squares in the toolbar to open the menu. Enter `webx://settings` in the address bar to customize WebX.

WebX is an unsigned early release. It runs on 64-bit Windows with .NET Framework 4.8 and the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). To upgrade, close WebX and replace the program files. Your profile stays in `%LOCALAPPDATA%\WebX`.

### Default browser

WebX leaves your Windows defaults alone on launch. To opt in, open **Settings → Default browser** or enter `webx://settings/defaultbrowser`. Select **Make WebX default** and confirm your choice for HTTP and HTTPS in Windows. Keep the executable in its chosen folder. If you move it, repeat these steps from its new location. Links from other apps can reuse a running regular window. A private window never takes those links.

### Private browsing

Select **Private window** on the new tab page or press **Ctrl+Shift+N**. Look for the purple tab strip and Private badge. New tabs in that window stay private. WebX skips history, address suggestions, closed tabs and session restore for private pages. Private tabs share a temporary session. Close all of them to end it. Saved bookmarks, files and changes to preferences remain. Websites and your network can still see your activity.

## Download several files

Open the full **Download manager** with **Ctrl+J**. The toolbar download button opens a small panel alongside the page. Use the expand button to see the queue, transfer speed and file search together.

1. Under **Add links**, paste text containing direct HTTP or HTTPS file URLs, import a text file or use **Find on page** to choose links from the current page. WebX accepts up to 50 links at once and 100 unfinished items per queue. It skips duplicates in that queue.
2. Choose **Check links** if you want file sizes and availability before downloading. This sends HEAD requests to the sites without browser cookies. Some servers decline checks. You can still try an **Unverified** link or select **Available only**.
3. Give the package a name or leave it blank to group files by site. Select **Queue**, then start a file, a package or the whole queue. Search by file, package or site. **Clear finished** removes entries from the list and keeps saved files.
4. Expand **Connection settings** to change the limits for queued links. **Files at once** accepts 1–10 and defaults to 2. **Chunks per file** accepts 1–8 and defaults to 1. Changes apply as files start. Higher limits can increase memory and network use.

WebX can split a file across connections when it is at least 2 MiB and the server supports byte ranges and supplies a strong ETag. Each chunk needs at least 1 MiB. If the server changes the file or refuses a range, WebX can restart the transfer with a single connection.

### GoFile shares

Paste public GoFile share links under **Add links** and select **Find files**. WebX opens the listings one at a time in a guest session without your profile cookies. It shows the file names and sizes available on each page. Choose up to 50 files, select **Queue**, then **Start**. If a previous version queued the share page itself, choose **Review files**.

WebX reads up to 100 visible file rows per share. It checks the file ID and name again before using the site's download button. Guest transfers use up to two live pages per queue, including paused transfers. They use the site's connection and restart from the beginning after closing WebX. For a restricted, expired or changed share, choose **Open page** to check what the site offers.

### What happens when you close WebX

WebX encrypts unfinished regular direct links, including any URL parameters, and queued GoFile selections for your Windows account. Reopen **Ctrl+J** and choose **Start** to continue in the current download folder. Links can expire. After a normal close, a matching single-connection partial file can resume if the site confirms the same version. Multi-chunk files restart after closing the app. Cancel unwanted links to remove them from the saved queue.

Private queues are temporary. Closing the last private tab stops private downloads. Downloads started by a site's own button can keep going after you close the tab, but end when the window closes. **Finishing** means the browser is still confirming the result. If **Review** appears, use it to check for a browser prompt.

Direct downloads use separate requests without browser cookies. Use the website’s own download button for files that require sign-in. The link finder reads ordinary file links on the current page. It does not capture players or streaming media.

WebX saves batch downloads under unique names. Certain executable and shortcut file types get a `.download` suffix. Choose a folder that supports Windows Internet zone information, such as a local NTFS folder.

![WebX download manager with four sample files waiting to start](Art/DownloadManager.png)

## Recovery, permissions and updates

- **Crash recovery** offers to restore regular pages after an unexpected exit. When history is enabled, WebX protects the recovery list with your Windows account and tracks up to 24 page addresses per window. A restore opens up to 24 pages, with background pages loading when selected. A normal exit removes that window’s recovery list. Unsaved forms and playback positions are outside the recovery list.
- **Site permissions** opens from the icon beside a website address. Manage access to the camera, microphone, location, notifications and other features. Allowing access requires confirmation. Review stored decisions at `webx://settings/permissions`. Ask or Default restores the runtime’s policy, which can be silent for some permissions.
- **Browser updates** are under **Settings → About WebX**. By default, regular windows check the public [nothoov/WebX releases](https://github.com/nothoov/WebX/releases) on GitHub once per day while running. You can turn checks off. WebX downloads a new version when you choose **Install**. It checks the Windows ZIP against the release’s SHA-256 digest and verifies the packaged version. These builds are unsigned. Reopen WebX to use the update. The previous executable is kept under `%LOCALAPPDATA%\WebX\Previous versions` or beside the app when it is on a different drive.

## Make it yours

| Feature | What you can do |
| --- | --- |
| WebX Guard | Click the shield for a live count of blocked requests. Change ad and tracker filtering, block scripts or make an exception for a site. |
| Tabs | Drag tabs into order. Choose horizontal or collapsible vertical tabs, or switch on Compact toolbar in Appearance. Restore up to 24 regular pages on startup. |
| Memory saver | Sleep idle tabs manually or automatically after five minutes or ten seconds. Automatic sleeping starts off. WebX skips the active tab and tabs playing audio, loading or downloading. |
| New tab | Choose Dusk, Aurora or Slate. Show or hide the clock, edit shortcuts or start with a blank page. |
| Search | Click the empty address bar or press Ctrl+L to see up to five recent visits when history is on. Type to search tabs, shortcuts, bookmarks and history locally. Choose a result with the arrow keys and Enter. Try `@gh webview2` for GitHub or `@wiki astronomy` for Wikipedia. Right-click the address bar to copy a clean link or manage site search. |
| Profile | Edit your local name and icon, import bookmarks from HTML, or export bookmarks and selected preferences as JSON. Backups exclude history, passwords and cookies. |
| Extensions | Load compatible unpacked extensions from trusted folders in a regular profile. Store installation and extension toolbar popups are unavailable. |

<p align="center">
  <a href="Art/Menu.png"><img src="Art/Menu.png" width="49%" alt="WebX menu"></a>
  <a href="Art/GetStarted.png"><img src="Art/GetStarted.png" width="49%" alt="WebX settings"></a>
</p>

## Watch and listen

When ad filtering is enabled on YouTube, Guard checks known ad requests, hides promoted slots and removes separate ad entries from supported player responses. It also uses a visible **Skip** button when available. The shield count covers blocked requests only. Some ads may still play, including ads delivered within the video. The player rules ship with WebX updates.

The **waveform** button opens the active tab’s volume slider. It adjusts supported players from 0% to 300% while they play. Click the percentage to return to 100%. High gain can distort sound. Protected streams and some embedded players control their own volume.

If sound drifts out of sync, try **Ctrl+Shift+Y**. WebX requests a short seek on a playing video, including in fullscreen. A fixed offset in the recording or audio device can remain. The waveform panel shows the video resolution, dropped frames and whether WebX is processing audio.

A fresh tab at 100% uses direct audio. After boosting, **Reload with direct audio** removes processing by reloading the page. Save your position first. Hardware acceleration is enabled when available under **Settings → System**. Close all WebX windows and reopen after changing it.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+L | Focus the address bar |
| Ctrl+T / Ctrl+W | Open or close a tab |
| Ctrl+Shift+T | Reopen a closed regular tab |
| Ctrl+N / Ctrl+Shift+N | Open a regular or private window |
| Ctrl+Tab / Ctrl+Shift+A | Switch tabs or search tabs |
| Ctrl+D / Ctrl+B | Toggle a bookmark or open bookmarks |
| Ctrl+Shift+B | Show or hide the bookmarks bar |
| Ctrl+H / Ctrl+J | Open history or the download manager |
| Ctrl+Shift+R / Ctrl+F5 | Reload the current page without using the cache |
| Ctrl+, / Alt+F | Open settings or the WebX menu |
| Ctrl+Space / Shift+Esc | Open more tools or the task manager |
| Ctrl+Shift+Y | Request playback resync |
| Ctrl+Plus / Ctrl+Minus / Ctrl+0 | Zoom in, zoom out or reset to 100% |
| F11 / Esc | Enter or exit fullscreen |

To adjust zoom, open the menu and use the minus and plus buttons. Select the percentage to reset it. A new tab can scale from 50% to 200% without resizing the toolbar. Websites support 30% to 400%.

## Privacy and compatibility

- WebX Guard checks requests locally against the bundled [HaGeZi Multi NORMAL list](https://github.com/hagezi/dns-blocklists). **Filter lists → Update filter list** downloads a fresh copy from GitHub. Ads delivered directly by the site may still appear. Fingerprint filtering targets known scripts and hosts. The experimental cookie setting restricts outgoing cross-site cookies. Embedded pages may still read their own cookies.
- Regular browsing keeps up to 500 distinct addresses. The optional **Restore previous tabs** startup preference uses the latest saved regular session. Crash recovery tracks windows separately.
- Sites that require external apps, custom protocols or privileged popups may have trouble signing in. The website language setting requests a preferred language from sites. The WebX interface is in English.
- WebX uses [WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/) for website rendering. The Evergreen Runtime handles engine updates separately from WebX releases.

## Build from source

The C# Windows Forms host manages windows, tabs, downloads and request filtering. The HTML, CSS and JavaScript in [UI](UI) run in a separate WebView2 profile. Website tabs have the WebX message bridge disabled.

On Windows x64 with .NET Framework 4.8, open PowerShell in the extracted folder containing `build.ps1`.

```powershell
.\build.ps1 -Test
.\dist\WebX.exe
```

The build script downloads the pinned WebView2 SDK, checks its SHA-256 digest, compiles WebX and tests addresses, Guard, link cleaning, default browser registration, update packages and download file names. Registration tests use a simulated registry. The output is in `dist\`. An optional [Windows build workflow](ci/build-windows.yml.example) is included as a template. To enable it in a fork, copy it to `.github/workflows/build.yml`.

For additional tests on Windows, run these commands after the build. They reuse the cached SDK and use isolated local fixtures. The GoFile and YouTube checks use simulated pages.

```powershell
.\Tests\NativeDownloads.ps1
.\Tests\ChunkedDownloads.ps1
.\Tests\NativeDownloads.ps1 -Queue
.\Tests\GoFileDownloads.ps1
.\Tests\Shortcuts.ps1
.\Tests\YouTubeGuard.ps1
.\Tests\Zoom.ps1
```

With Node.js installed, run `node Tests/AddressMatches.cjs` to check address suggestions.

## Help and credits

Get help in [Discord](https://discord.gg/89YeTh3zgB) or open [About WebX](Art/About.png) at `webx://settings/help`. For bugs, include your WebX version, Windows version and steps to reproduce in a [GitHub issue](https://github.com/nothoov/WebX/issues). Remove personal details from screenshots.

See the [artwork](Art/Design.md), [icon credits](Brands.md) and [component licenses](Notices). The [GPLv3 license](Notices/HaGeZi.txt) applies to the bundled filter list in `Rules/normal.txt.gz`. The custom WebX source has no project-wide license.
