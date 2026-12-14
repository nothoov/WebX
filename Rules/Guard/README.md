# WebX Guard rules

The browser uses three embedded files. This folder also contains their source and an offline rebuild tool. The engine and the rules have separate upstream releases.

| File | Use |
| --- | --- |
| `filters.txt.gz` | UTF-8 network, exception, cosmetic and scriptlet rules with the default permission mask |
| `trusted.txt.gz` | Four reviewed YouTube literal key replacements with permission mask 1 |
| `resources.json.gz` | The adblock-rust resource array with local redirects, scriptlets and their dependencies |
| `inputs.json.gz` | Original upstream inputs stored as a gzip-compressed JSON object with relative file names and base64 values |
| `upstream.json` | Source URLs and SHA-256 digests for each original input |

## Build or check the bundled data

Use Node.js 24 from the source tree. These commands need no network connection or npm packages. They never execute code from the input archive.

```powershell
node Rules/Guard/rebuild.cjs --verify
node Rules/Guard/rebuild.cjs
```

The first command checks every source hash and compares the regenerated outputs with the bundled data after decompression. The second writes the three browser files. To read an original input, run the following example from the same directory.

```powershell
node -e "const fs=require('node:fs'), z=require('node:zlib'); const inputs=JSON.parse(z.gunzipSync(fs.readFileSync('Rules/Guard/inputs.json.gz'))); process.stdout.write(Buffer.from(inputs['src/js/resources/json-prune.js'],'base64'))"
```

## How the rules are prepared

We use [the upstream list catalog](https://github.com/brave/adblock-resources/blob/52f72b17fc97543047267a3ef1cd243247cee164/filter_lists/list_catalog.json) as a reference for desktop sources. The snapshot includes EasyList, EasyPrivacy, uBlock Origin's base, annual, general, privacy, badware, resource abuse, unbreak, quick fix and link shortener lists, plus first-party and compatibility filters from the adblock-lists project. See [the exact sources](upstream.json) and [license information](../../Notices/GuardRules.txt).

The builder evaluates conditional list sections for desktop Chromium, takes included sources from the manifest, removes comment lines and deduplicates rules. The engine decides which syntax it supports. A source rule count can exceed the number of compiled rules.

The builder reads static declarations and registration metadata from the pinned uBlock Origin source. It keeps an explicit set of scriptlets, connects their dependencies by name and encodes them as resources. Site rules for automated clicks, account attestation edits, cookie writers and arbitrary script replacements are excluded. Redirects use packaged data.

Desktop YouTube XHR responses use `json-prune-xhr-response` to remove specific ad keys. The four privileged rules match literal key names on desktop player and get_watch fetches and on the TV site's XHR responses. The get_watch rule comes from the pinned [Quick Fixes list](https://github.com/uBlockOrigin/uAssets/blob/887ea7fdec5df1f0bb2713d0706708b43d78a688/filters/quick-fixes.txt#L102). The trusted file has its own pinned hash.

The host sends playback requests to the Rust matcher before applying its fallback exclusions. [YouTubePlayer.js](../../YouTubePlayer.js) runs at document creation to handle initial player data, prefetches and watch or playlist envelopes. It targets ad fields inside known player objects and leaves media streams alone. For embedded players, the registration checks both the approved top-level origin and the player's HTTPS origin. The Skip fallback is separate and uses visible player controls on supported top-level pages.

This is a WebX selection of upstream lists and features. The component delivery service, platform-specific rules and browser-specific modifications in other browsers differ. Sites can change between releases. The separate domain-list refresh does not replace the scriptlets.

## Maintaining the snapshot

Only change these inputs in a reviewed source update. Pin each GitHub revision. For the EasyList feeds, record the version and commit from the response headers in the notice, then retain the original downloaded bytes in the input archive. Update the manifest with the source URLs and hashes. Preserve key order across both files.

Inspect changed scriptlets, helper functions, local redirects and privileged rules before rebuilding. If the trusted file changes, validate every line against the intended player fields before updating the trusted hash. Verify the generated files and run the native and browser tests. Publish the matching source snapshot with each release.
