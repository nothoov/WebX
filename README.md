<p align="center">
  <img src="UI/mark.png" width="86" alt="WebX metallic X">
</p>

<h1 align="center">WebX</h1>

<p align="center">
  A Windows browser with per-site privacy controls, optional tab sleeping and a live audio booster.
</p>

<p align="center">
  <a href="https://github.com/nothoov/WebX/releases/download/v0.1/WebX-v0.1-Windows-x64.zip"><strong>Download v0.1 for Windows x64</strong></a> ·
  <a href="https://github.com/nothoov/WebX/releases/tag/v0.1">Release notes</a> ·
  <a href="https://discord.gg/89YeTh3zgB">Discord support</a> ·
  <a href="https://github.com/nothoov/WebX/issues">Report an issue</a>
</p>

![WebX new tab with a mountain lake wallpaper and shortcut tiles](Art/Preview.png)

## Get started

1. Download the **Windows x64** ZIP above. The [source archive](https://github.com/nothoov/WebX/archive/refs/tags/v0.1.zip) is for developers.
2. Extract the entire ZIP and keep the `Licenses` folder with `WebX.exe`.
3. Open **WebX.exe**. Use the four squares in the toolbar to open the menu. Enter `webx://settings` in the address bar to customize WebX.

WebX v0.1 is an unsigned early release. It runs on 64-bit Windows with .NET Framework 4.8 and the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). WebX leaves your default browser unchanged. To upgrade, close WebX and extract a new release into a separate folder. Your profile stays in `%LOCALAPPDATA%\WebX`.

## Make it yours

| Feature | What you can do |
| --- | --- |
| WebX Guard | Click the shield for a live count of blocked requests. Change ad and tracker filtering, block scripts or make an exception for a site. |
| Tabs | Drag tabs into order. Switch between horizontal and vertical layouts. Restore up to 24 regular pages on startup. |
| Memory saver | Sleep idle tabs manually or automatically after five minutes or ten seconds. Automatic sleeping starts off. WebX skips the active tab and tabs playing audio, loading or downloading. |
| New tab | Choose Dusk, Aurora or Slate. Show or hide the clock, edit shortcuts or start with a blank page. |
| Search | Choose Google, DuckDuckGo or Bing. Try `@gh webview2` for GitHub or `@wiki astronomy` for Wikipedia. Right-click the address bar to copy a clean link or manage site search. |
| Profile | Edit your local name and icon, import bookmarks from HTML, or export bookmarks and selected preferences as JSON. Backups exclude history, passwords and cookies. |
| Extensions | Load compatible unpacked extensions from trusted folders in a regular profile. Store installation and extension toolbar popups are unavailable in v0.1. |

<p align="center">
  <a href="Art/Menu.png"><img src="Art/Menu.png" width="49%" alt="WebX menu"></a>
  <a href="Art/GetStarted.png"><img src="Art/GetStarted.png" width="49%" alt="WebX settings"></a>
</p>

## Watch and listen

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
| Ctrl+H / Ctrl+J | Open history or downloads |
| Ctrl+Space / Shift+Esc | Open more tools or the task manager |
| Ctrl+Shift+Y | Request playback resync |
| F11 / Esc | Enter or exit fullscreen |

## Privacy and compatibility

- WebX Guard checks requests locally against the bundled [HaGeZi Multi NORMAL list](https://github.com/hagezi/dns-blocklists). **Filter lists → Update filter list** downloads a fresh copy from GitHub. Ads delivered directly by the site may still appear. Fingerprint filtering targets known scripts and hosts. The experimental cookie setting restricts outgoing cross-site cookies. Embedded pages may still read their own cookies.
- Regular browsing keeps up to 500 distinct addresses. Private tabs use a separate in-private profile and skip WebX history and closed-tab lists. Saved bookmarks, downloads and shared preferences remain. Multiple windows share one saved session, so the latest save takes precedence.
- Sites that require external apps, custom protocols or privileged popups may have trouble signing in. The website language setting requests a preferred language from sites. The WebX interface is in English.
- WebX uses [WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/) for website rendering. The Evergreen Runtime handles engine updates. WebX application updates are manual.

## Build from source

The C# Windows Forms host manages windows, tabs, downloads and request filtering. The HTML, CSS and JavaScript in [UI](UI) run in a separate WebView2 profile. Website tabs have the WebX message bridge disabled.

On Windows x64 with Git, PowerShell and .NET Framework 4.8, run the following commands.

```powershell
git clone https://github.com/nothoov/WebX.git
cd WebX
.\build.ps1 -Test
.\dist\WebX.exe
```

The build script downloads the pinned WebView2 SDK, verifies its SHA-256 digest, compiles WebX and runs the address, Guard and link-cleaning tests. The output is in `dist\`. An optional [Windows build workflow](ci/build-windows.yml.example) is included as a template. To enable it in a fork, copy it to `.github/workflows/build.yml`.

## Help and credits

Get help in [Discord](https://discord.gg/89YeTh3zgB) or open [About WebX](Art/About.png) at `webx://settings/help`. For bugs, include your WebX version, Windows version and steps to reproduce in a [GitHub issue](https://github.com/nothoov/WebX/issues). Remove personal details from screenshots.

See the [artwork](Art/Design.md), [icon credits](Brands.md) and [component licenses](Notices). The [GPLv3 license](Notices/HaGeZi.txt) applies to the bundled filter list in `Rules/normal.txt.gz`. The custom WebX source has no project-wide license.
