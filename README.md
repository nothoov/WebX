<p align="center">
  <img src="UI/mark.png" width="86" alt="WebX metallic X">
</p>

<h1 align="center">WebX</h1>

> [!IMPORTANT]
> **WebX has been discontinued.**
>
> I’m no longer developing or maintaining WebX. [Version 0.3.1](https://github.com/nothoov/WebX/releases/tag/v0.3.1) is the final release. No further WebX updates or security fixes are planned.
>
> Thank you to everyone who tried WebX and shared feedback.
> 
> Use [Raven](https://github.com/nothoov/Raven)

<p align="center">
  A Windows browser with split view, tab groups, WebX Guard, batch downloads and live audio controls.
</p>

<p align="center">
  <a href="https://github.com/nothoov/WebX/releases"><strong>Past releases for Windows x64</strong></a> ·
  <a href="https://discord.gg/89YeTh3zgB">Community Discord</a>
</p>

![WebX new tab with a mountain lake wallpaper and shortcut tiles](Art/Preview.png)

## Final release for Windows x64

The downloads and instructions below are for **WebX 0.3.1**.

- [Run Setup](https://github.com/nothoov/WebX/releases/download/v0.3.1/WebX-v0.3.1-Setup-x64.exe) to install WebX for your Windows account. You can remove it from Windows Settings.
- [Download the portable ZIP](https://github.com/nothoov/WebX/releases/download/v0.3.1/WebX-v0.3.1-Windows-x64.zip) to run WebX without installing it. Extract the entire ZIP and keep the `Licenses` folder with `WebX.exe`. Profile data still lives in your Windows account.
- [Download the source](https://github.com/nothoov/WebX/releases/download/v0.3.1/WebX-v0.3.1-Source.zip) to build it yourself.

Open WebX and use the four squares in the toolbar to open the menu. Enter `webx://settings` in the address bar to customize the browser.

WebX is an unsigned early release. It runs on 64-bit Windows with .NET Framework 4.8 and the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). To upgrade, close WebX and replace the program files. Your profile stays in `%LOCALAPPDATA%\WebX`.

### Bring your pages over

Open **Settings → Get started → Import from another browser → Choose profile** in a regular tab. Select a local Brave profile, choose history or bookmarks, then click **Import selected**. If the database is busy, close the source browser and retry. WebX reads the original files locally and skips duplicate addresses. WebX keeps nested bookmark folders during profile import. Folder organization stays local when you sync bookmarks. Each import supports up to 3,000 bookmarks and 10,000 history entries, subject to storage limits. You can also import bookmarks from an HTML file.

### Import saved passwords

1. In Brave, open `brave://password-manager/settings`. Under **Export passwords**, select **Download file**. Save the [exported CSV](https://support.brave.app/hc/en-us/articles/360018185951-How-do-I-use-the-built-in-password-manager) in a private folder on this computer.
2. In a regular WebX tab, open [Autofill and passwords](Art/Passwords.png) at `webx://settings/autofill`. Choose **Import CSV**, select the file and review the counts. Existing logins stay unchanged.
3. Confirm the import and check **Manage passwords**. Delete the CSV once you have verified the import. Anyone who can open the file can read the passwords. Never attach it to a support ticket.

WebX accepts local UTF-8 password CSV files up to 16 MiB with `url`, `username` and `password` columns. The limit is 10,000 saved logins. WebX skips unsupported addresses and matches each login to the exact HTTPS site and port. It encrypts saved logins with Windows data protection for the current Windows account. **Offer to save passwords** controls WebView2’s separate store for new sign-ins.

On a matching site, select the **key** in the address bar to fill a supported form. To allow automatic sign-in, choose **Manage passwords → Edit login → Sign in automatically → Save** and confirm the site. This starts off for every import. Only one account per site can sign in automatically. WebX tries once per site in a regular window, on a focused page with a recognizable username and password form that submits to the same HTTPS site.

Active sessions, cookies and passkeys stay in the original browser. Some sites use separate login steps, single sign-on or extra verification. Complete those steps on the site. Private tabs have no access to WebX passwords.

### Sync bookmarks between PCs

Sync starts off. In a regular window, open **Settings → Get started → Bookmark sync → Choose folder**. Select a private folder that already syncs between your PCs through a service such as OneDrive. Choose that same folder in WebX on the other PC.

WebX merges web bookmarks by URL. It checks for changes after edits and about once a minute while a regular tab is active. Use **Sync now** to check immediately. Allow time for your folder service to transfer the files. Title changes and deletions sync too. If two devices rename the same link offline, they settle on one title. **Disconnect** keeps your local bookmarks and leaves the folder files in place.

**Keep this folder private.** The JSON files contain readable titles and full URLs, which can include personal links. Anyone with write access can change your bookmarks. Bookmarks you save in private tabs join the same collection. Passwords, history, cookies, open tabs and extensions stay out of these files. Each profile writes its own file, with a limit of 10,000 bookmarks and 4 MiB per file.

### Install extensions

[View the WebX extension controls](Art/Extensions.png)

1. In a regular window, click the **puzzle piece** beside the address bar and choose **Chrome Web Store**.
2. Open a public Manifest V3 extension listing. Select **Add to WebX** in the WebX toolbar. The store’s own Chrome button may be unavailable.
3. WebX checks the package signatures and extension ID. Review the name, ID and permissions. Choose **Trust and add** only if you trust the extension, then reload any open sites where you want to use it.

New extensions are pinned by default. Click an icon to open its popup, options or management page. The puzzle piece lists all enabled extensions, including icons that don’t fit in the toolbar. Use the pin beside an extension to hide or restore its icon. An initial appears when no suitable icon is available.

**Use the current tab.** Open a website in a regular tab and click the extension icon. WebX directs supported popup and worker queries to that tab, even when another tab has the same URL. For compatible Manifest V3 extensions without a popup, the toolbar can also run a command directly through the extension’s background worker.

WebX uses [WebView2’s extension API](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2profile7). Extensions keep their existing permissions and stay off in private tabs. A WebX toolbar click cannot grant temporary [activeTab access](https://developer.chrome.com/docs/extensions/develop/concepts/activeTab). Extensions that depend on that grant, native side panels, dynamic popups or live badges may still have limited functionality.

**Updates.** WebX checks enabled Chrome Web Store extensions about every six hours while a regular window is open. Checks send the extension ID, version and browser version to Google. WebX verifies package signatures and IDs, and asks you to review new access or changes to extension capabilities. Open **Settings → Extensions** (`webx://settings/extensions`) to review changes, check now or switch off automatic updates. Reload open pages after an update.

For compatible store and ZIP extensions, WebX adds a small loader to its local copy so the worker can respond to toolbar clicks. Run **Check now** to refresh older store installations. Reinstall an older ZIP from its developer to get the new controls. Unpacked folders stay untouched and only get popup routing. Update those files yourself and keep the folder in place.

### Resume tabs and videos

In **Settings → Get started → When WebX opens**, select **Restore previous tabs** to reopen up to 24 regular tabs. WebX selects the last regular page you used and loads the others as you visit them.

**Settings → Privacy and security → Resume videos** is on by default and requires **Save browsing history**. WebX remembers the playback time of up to 500 supported videos locally, including individual YouTube playlist items. It checks progress during playback and again when you close a tab or window. You can also revisit a video without restoring your tabs. Finishing a video clears its position. Clearing browsing history removes all saved positions.

Private tabs and live streams are excluded. A player must expose a stable video identity and allow seeking. The player can limit seek precision or override the position. A sudden shutdown can lose the last few seconds. WebX can only resume progress recorded after you install this version.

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

The manager shows a 30-second speed graph during transfers. **Speed limit** caps queued direct links across their connections in this window. Regular and private queues have separate limits. Website, GoFile and media downloads use their own connections.

WebX can split a file across connections when it is at least 2 MiB and the server supports byte ranges and supplies a strong ETag. Each chunk needs at least 1 MiB. If the server changes the file or refuses a range, WebX can restart the transfer with a single connection.

### Save a YouTube playlist

Right-click the video while playing a playlist and open **Download video → Entire playlist as MP3** or **Entire playlist as MP4**. You can also right-click a playlist link or open **WebX menu → Save and share** on the playlist page. If you only see the single-video options, open the playlist from its title so the address includes `list=`.

Choose a destination and name the new folder. WebX saves each available public item as a separate numbered file in playlist order, starting at the beginning. If the folder name already exists, WebX chooses a new one. For a changing YouTube Mix, choose **YouTube Mix as MP3** or **YouTube Mix as MP4** and a limit of 1–500 items. The default is 25.

Press **Ctrl+J** to see progress, cancel, or open the folder afterward. Completed files stay on disk if you cancel or another item fails. Keep WebX running until the playlist finishes. Live, private, protected or unavailable items may be skipped. Use these options only for media you have permission to download.

### Save video or audio

Right-click a video or link and choose **Video as MP4** or **Audio as MP3** in the download submenu. If a site replaces the menu, use **WebX menu → Save and share** to try the current page. Choose a new file name. Press **Ctrl+J** to follow progress or cancel. WebX can run two conversions at once. Keep the window open until they finish.

On first use, WebX offers to install [yt-dlp](https://github.com/yt-dlp/yt-dlp), [FFmpeg](https://github.com/GyanD/codexffmpeg) and [Deno](https://github.com/denoland/deno) from their GitHub releases. The downloads total about 179 MiB and the tools use about 330 MiB installed. WebX checks pinned SHA-256 digests. The helper receives the selected address without browser cookies. It may contact the site and its media hosts directly. Only save media you have permission to download. Some sites, live streams, protected media and signed-in players are unsupported.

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

- **Window recovery** reloads the interface if its renderer stops. If the entire browser engine stops, WebX rebuilds the window, reopens the visible pages and leaves other tabs asleep until selected. Unsaved edits, private sign-ins and active browser downloads can be lost. If recovery fails, WebX offers to retry or close the window.
- **Crash recovery** offers to restore regular pages after an unexpected exit. When history is enabled, WebX protects the recovery list with your Windows account and tracks up to 24 page addresses per window. A restore opens up to 24 pages, with background pages loading when selected. A normal exit removes that window’s recovery list. Unsaved forms and playback positions are outside the recovery list.
- **Site permissions** opens from the icon beside a website address. Manage access to the camera, microphone, location, notifications and other features. Allowing access requires confirmation. Review stored decisions at `webx://settings/permissions`. Ask or Default restores the runtime’s policy, which can be silent for some permissions.
- **Browser updates** are under **Settings → About WebX**. By default, regular windows check the public [nothoov/WebX releases](https://github.com/nothoov/WebX/releases) on GitHub once per day while running. You can turn checks off. Choose **Install** for a manual update. To prepare updates automatically, enable **Install updates on exit**. Once an update is ready, close your other WebX windows first and exit the window that prepared it last. WebX attempts to restore the previous executable if replacement fails. It checks the Windows ZIP against the release’s SHA-256 digest and verifies the packaged version. These builds are unsigned. Reopen WebX to use the update. The previous executable is kept under `%LOCALAPPDATA%\WebX\Previous versions` or beside the app when it is on a different drive.

## Fixed in WebX 0.3.1

Hovering over a background tab could leave its page stuck at thumbnail size when you switched back. WebX now shrinks a copy of the visible page for previews. Sleeping tabs and pages you haven’t opened yet show a text card. Private tabs skip previews.

## New in WebX 0.3

- **Find an action.** Press **Ctrl+K** and type a command such as “Screenshot” or “Gaming mode”. Use **Customize toolbar** to reorder buttons and hide ones you rarely use. Page color matching is optional and works on pages that supply a supported theme color.
- **Organize tabs.** Hover for a preview, collapse a group, or save a workspace to return to later. Drag a regular tab out to a new window or into another window in the same profile. Moving between windows reopens the address and keeps pin and mute settings. Save unfinished forms first. The page’s back and forward history stays behind.
- **Separate profiles.** Set up a second local profile for work or a shared computer. From a secure page, choose **More tools → Save and open as app** to open the site in its own window. It shares your selected profile and saves the HTTPS address without the query or fragment.
- **Read later.** Open **Ctrl+B** for folders and the reading list. WebX tracks reading progress on supported pages with history enabled. Private pages don’t contribute progress. Press **Alt+R** for reader view.
- **Control a site.** Open site information beside the address to inspect the connection, manage permissions or clear that site’s data. WebX remembers zoom by site. Private zoom changes stay in memory.
- **Use page tools.** Isolate a video with Cinema mode or save a region, visible area or full page as PNG. Very large pages may be scaled down or exceed the capture limit. Translation opens Google Translate and sends your selected text or the page address when you choose that action.
- **Choose what to share.** Address matches use local activity. Optional live suggestions send search text to DuckDuckGo and stay off in private tabs. Optional crash reports stay on this PC.
- **Watch resource use.** Performance shows CPU, memory and GPU readings when Windows supplies them. Gaming mode puts eligible idle tabs to sleep sooner while WebX is in the background. Audio and downloads stay active.
- **Recover from interruptions.** WebX can rebuild its interface if the browser control stops responding. Failed page loads offer recovery actions. Some interrupted pages may need to reload.

## Make it yours

| Feature | What you can do |
| --- | --- |
| WebX Guard | Click the shield for a live count of blocked requests. Change ad and tracker filtering, block scripts or make an exception for a site. |
| Tabs | Drag tabs into order. Choose horizontal or collapsible vertical tabs, or switch on Compact toolbar in Appearance. Restore up to 24 regular pages on startup. |
| Pin and manage tabs | Right-click a tab to pin it, mute it or put an idle background tab to sleep. **Restore previous tabs** remembers pins on regular pages when history is enabled. Use **Close other tabs** or **Close tabs to the right** to tidy up. Both skip pinned tabs, playing audio, the mini player, active tab downloads and tabs in the other privacy mode. |
| Page history | Right-click Back or Forward to jump to one of the 12 nearest pages in that tab. |
| Reader view | On an article, press **Alt+R** or choose **WebX menu → Reader view**. Adjust the text size or switch between Night, Paper and Sepia. Press **Esc** to return to the same spot. Some page layouts lack readable article text. |
| Split view | With a site open, choose **WebX menu → Split view**. Pick another website tab, click a pane to control it, and use the split button to resize, mute either side or end the split. |
| Tab library | Under **History** or **More tools**, choose **Workspaces and tab library**. Save up to 24 regular pages per group. With history enabled, reopen recently closed tabs and windows in the current window. Background pages load when selected. |
| Task manager | Press **Shift+Esc** to check individual renderer memory and sleep an eligible background tab. Tabs can share a renderer, so adding the readings can double-count memory. |
| Memory saver | Sleep idle tabs manually or automatically after five minutes or ten seconds. Automatic sleeping starts off. WebX skips the active tab and tabs playing audio, loading or downloading. |
| New tab | Choose Dusk, Aurora or Slate. Show or hide the clock, edit shortcuts or start with a blank page. |
| Search | Click the empty address bar or press Ctrl+L to see up to five recent visits when history is on. Type to search tabs, shortcuts, bookmarks and history locally. Choose a result with the arrow keys and Enter. Try `@gh webview2` for GitHub or `@wiki astronomy` for Wikipedia. Right-click the address bar to copy a clean link or manage site search. |
| Profile | Edit your local name and icon, import bookmarks from HTML, or export bookmarks and selected preferences as JSON. Backups exclude history, passwords and cookies. |
| Extensions | [Install from a store listing](#install-extensions), pin icons to the toolbar or load a local extension. |

<p align="center">
  <a href="Art/Menu.png"><img src="Art/Menu.png" width="49%" alt="WebX menu"></a>
  <a href="Art/GetStarted.png"><img src="Art/GetStarted.png" width="49%" alt="WebX settings"></a>
</p>

## Watch and listen

WebX Guard checks new tabs opened by websites, including pop-ups triggered by clicking a player. It checks the destination and early redirects against ad filters and known advertising links. Blocked pop-ups count toward the opening tab’s Guard total. Disabling Guard or ad filtering for that site turns off these ad checks.

When ad filtering is on, WebX Guard checks YouTube playback requests against the Rust engine's rules, hides promoted slots and removes ad entries from supported player, prefetch and playlist responses. If a skippable ad still appears, Guard looks for the player's visible **Skip** control. The shield count covers blocked requests only. Some ads may still play, including ads delivered within the video. The player rules ship with WebX updates.

The **waveform** button opens the active tab’s volume slider. It adjusts supported players from 0% to 300% while they play. Click the percentage to return to 100%. High gain can distort sound. Protected streams and some embedded players control their own volume.

Turn on **Equalizer** for five bands from 60 Hz to 12 kHz. Start with **Clear speech** for dialogue or **Bass boost** for music. If sound arrives before the picture, use **Audio delay** to add up to one second. In a regular tab, **Site preset** saves volume, EQ and delay for the current origin. Choose **Apply** when you want to reuse them. **Picture in picture** detaches supported videos into a floating video window.

If sound drifts out of sync, try **Ctrl+Shift+Y**. WebX requests a short seek on a playing video, including in fullscreen. A fixed offset in the recording or audio device can remain. The waveform panel shows the video resolution, dropped frames and whether WebX is processing audio.

A fresh tab at 100% uses direct audio. After boosting, **Reload with direct audio** removes processing by reloading the page. Save your position first. Hardware acceleration is enabled when available under **Settings → System**. Close all WebX windows and reopen after changing it.

### Music player

![Floating WebX player showing a sample track](Art/Music.png)

Start a song, then click the music note beside the waveform or press **Ctrl+Shift+M**. Close the browser window with **×** to leave the mini player on screen. The music tab stays awake even if you pause the song or hide the player.

WebX puts the other tabs in that window to sleep immediately, even with Memory saver off. Tabs that are loading or downloading get time to finish. If WebView2 declines to suspend a page, WebX retries without unloading it. **Show WebX** wakes the visible tabs. With Memory saver off, it also wakes background tabs that were awake when you closed the window. Tabs you put to sleep yourself stay asleep until selected.

- Click **−** on the player or press **Esc** to hide it. Playback continues. Click the WebX tray icon to bring back just the player.
- Right-click the tray icon for playback controls, **Show WebX** or **Exit WebX**.
- Click the pin to change whether the player stays on top. The down arrow sends the browser to the tray and the diagonal arrow returns to the playing tab.
- Closing the player while the browser is open leaves playback running. If you already closed the browser window with **×**, closing the last player exits that WebX window.

While the player has focus, press **Space** to play or pause, **Left** or **Right** to seek, and **Up** or **Down** for volume. Playlists, time, volume and track controls depend on the site. WebX supports standard web media and recognizes players on YouTube, SoundCloud, Apple Music and Spotify. Services can still require a login or restrict playback.

**Settings → System → Keep the mini player open when closing WebX** is on by default. Closing a window without a player, with private tabs, with sites set to clear data on close or after installing a browser update still exits. Closing the source tab stops playback. The separate options for opening the player on minimize and minimizing WebX to the tray start off.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+K | Search browser commands |
| Ctrl+Shift+S | Choose a screenshot area |
| Ctrl+L | Focus the address bar |
| Ctrl+T / Ctrl+W | Open or close a tab |
| Ctrl+Shift+T | Reopen a closed regular tab |
| Ctrl+N / Ctrl+Shift+N | Open a regular or private window |
| Ctrl+Tab / Ctrl+Shift+A | Switch tabs or search tabs |
| Ctrl+Shift+Page Up / Page Down | Move the active tab left or right within its pinned or unpinned section |
| Alt+R | Toggle Reader view on the current article |
| Ctrl+D / Ctrl+B | Toggle a bookmark or open bookmarks |
| Ctrl+Shift+B | Show or hide the bookmarks bar |
| Ctrl+H / Ctrl+J | Open history or the download manager |
| Ctrl+Shift+R / Ctrl+F5 | Reload the current page without using the cache |
| Ctrl+, / Alt+F | Open settings or the WebX menu |
| Ctrl+Space / Shift+Esc | Open more tools or the task manager |
| Ctrl+Shift+Y | Request playback resync |
| Ctrl+Shift+M | Open the floating music player |
| Ctrl+Plus / Ctrl+Minus / Ctrl+0 | Zoom in, zoom out or reset to 100% |
| F11 / Esc | Enter or exit fullscreen |

To adjust zoom, open the menu and use the minus and plus buttons. Select the percentage to reset it. A new tab can scale from 50% to 200% without resizing the toolbar. Websites support 30% to 400%.

## Privacy and compatibility

- WebX Guard uses [adblock-rust](https://github.com/brave/adblock-rust) 0.13.7 with [bundled network rules, page filters and scriptlets](Rules/Guard/README.md). WebX runs these through WebView2, which has different request and document APIs from Brave. The engine and these rules update with WebX. **Filter lists → Update filter list** updates the separate [HaGeZi Multi NORMAL domain list](https://github.com/hagezi/dns-blocklists). Fingerprint filtering targets known scripts and hosts. The experimental cookie setting restricts outgoing cross-site cookies. Embedded pages may still read their own cookies.
- Regular browsing keeps up to 500 distinct recent addresses alongside the imported history. Clearing history removes both and recently closed pages. Manually saved groups remain until deleted. The optional **Restore previous tabs** startup preference uses the latest saved regular session. Crash recovery tracks windows separately.
- Sites that require external apps, custom protocols or privileged popups may have trouble signing in. The website language setting requests a preferred language from sites. The WebX interface is in English.
- WebX uses [WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/) for website rendering. The Evergreen Runtime handles engine updates separately from WebX releases.

## Build from source

The C# Windows Forms host manages windows, tabs, downloads and request filtering. The HTML, CSS and JavaScript in [UI](UI) run in a separate WebView2 profile. Website tabs have the WebX message bridge disabled.

On Windows x64 with .NET Framework 4.8, install [stable x64 Rust](https://rustup.rs/) and the corresponding native linker (MSVC Build Tools with the Windows SDK for the default toolchain). Rust builds the Guard library only. The Windows release embeds it and needs no Rust installation. Open PowerShell in the extracted folder containing `build.ps1`.

```powershell
.\build.ps1 -Test
.\dist\WebX.exe
```

The build script downloads the pinned WebView2 SDK, checks its SHA-256 digest and builds Guard with the locked Cargo dependencies. Tests cover addresses, both Guard components, link cleaning, default browser registration, update packages, download file names and profile import. Registration tests use a simulated registry. The output is in `dist\`. An optional [Windows build workflow](ci/build-windows.yml.example) is included as a template. To enable it in a fork, copy it to `.github/workflows/build.yml`.

For additional tests on Windows, run these commands after the build. They reuse the cached SDK and use isolated local fixtures. The GoFile and YouTube checks use simulated pages.

```powershell
.\Tests\NativeDownloads.ps1
.\Tests\ChunkedDownloads.ps1
.\Tests\NativeDownloads.ps1 -Queue
.\Tests\NativeDownloads.ps1 -Logins
.\Tests\NativeDownloads.ps1 -VideoResume
.\Tests\GoFileDownloads.ps1
.\Tests\Shortcuts.ps1
.\Tests\YouTubeGuard.ps1
.\Tests\Zoom.ps1
.\Tests\Audio.ps1
.\Tests\Extensions.ps1
.\Tests\ExtensionTarget.ps1
.\Tests\ShellRecovery.ps1
.\Tests\Profiles.ps1
.\Tests\NativeDownloads.ps1 -BrowserTools
.\Installer\Build.ps1 -Test
.\Tests\TabActions.ps1
.\Tests\TabPreview.ps1
.\Tests\NativeDownloads.ps1 -NavigationHistory
.\Tests\NativeDownloads.ps1 -Reader
node Tests/BookmarkUI.cjs
node Tests/ExtensionUI.cjs
node Tests/ExtensionUpdatesUI.cjs
node Tests/MiniMedia.cjs
```

The sign-in tests use generated logins and a local page. Video tests close and reopen a separate test profile with a generated clip. Use `.\Tests\Audio.ps1 -MiniPlayer` for picture-in-picture. After installing the optional media tools, `.\Tests\NativeDownloads.ps1 -Media` converts a generated clip over loopback. With Node.js 24 installed, run `node Tests/Session.js` for tab restoration, `node Tests/AddressMatches.cjs` for address suggestions and `node Rules/Guard/rebuild.cjs --verify` to verify the bundled lists.

The shell recovery test runs a hidden WebX window with a fresh WebView2 profile and loopback pages. It deliberately stops the test window’s renderer and then its browser process to check that tab updates resume.

## About and credits

You can find [About WebX](Art/About.png) at `webx://settings/help`.

See the [artwork](Art/Design.md), [icon credits](Brands.md) and [component licenses](Notices). The [GPLv3 license](Notices/HaGeZi.txt) applies to the bundled filter list in `Rules/normal.txt.gz`. The custom WebX source has no project-wide license.
