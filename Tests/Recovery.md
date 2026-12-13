# Crash recovery checks

Use a disposable Windows account with WebView2 installed. Use only test URLs and end only the specific test WebX process when simulating a crash. Closing the window normally removes its recovery snapshot.

1. Enable browsing history and choose to continue the previous session at startup. Open three regular pages and a private tab with a unique URL. Wait one second. Open a second regular window. It should open without a restore prompt or a second copy of the first window's tabs.
2. Close the second window normally. End the first test process without closing its window. Start WebX with `--private`. No restore prompt should appear. Close this private window.
3. Open WebX normally. The offer should show three tabs, with no private host and no navigation before confirmation. Press Escape and close the window. Opening WebX again should offer the same three tabs.
4. Choose Restore. Check that each regular tab appears once, that the background tabs remain asleep and that selecting one loads its saved URL. Close normally and reopen. The startup preference should resume the tabs without a recovery prompt.
5. With different regular pages open in two windows, end both test processes. Reopen and choose Discard. The next launch should show neither a recovery offer nor the discarded tabs.
6. Clear browsing history in a window with open regular tabs. Verify that no `.tabs` files remain in `%LOCALAPPDATA%\WebX\Recovery`. Disable browsing history and visit a fresh URL. End the process and reopen. There should be no recovery prompt or automatic reopening of that URL.

With a custom `WEBVIEW2_USER_DATA_FOLDER`, snapshots live in its `WebX-Recovery` subfolder. Each snapshot can contain up to 24 regular URLs. The prompt combines whole windows up to 24 tabs and leaves additional windows available for a later launch.
