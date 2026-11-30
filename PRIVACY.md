# Privacy — GoWEDay Asset Toolchain

**The tool is fully offline. It opens no network connections of its own, for any reason.**

## What this means concretely
- No analytics, no telemetry, no update checks, no "phone home" of any kind.
- No accounts, no sign-in, no unique identifiers, no crash reporting from our code.
- Our code contains no HTTP client, no sockets, no DNS lookups — verified by an automated build test (`OfflineGuardTests`).
- The vendored parser library normally carries silent GitHub-URL download fallbacks (oodle / zlib-ng / unluac native libraries). In our fork these are **hard-disabled**: if a library is ever missing you get a console warning and a failing export — never a surprise download or an outbound connection. If you do hit that, place the named DLL next to the app (the tool tells you which one).

## What stays on your machine
- Your game folder path and mappings path — stored in the app's settings file (`%AppData%\geday\settings.json`) and never transmitted anywhere.
- Anything you export (meshes, audio, textures) — written only to the output folder you choose.

## The one component we don't control
The preview pane renders through **WebView2**, the Microsoft Edge runtime that ships with Windows. It is a separate OS component from Microsoft with its own privacy policy and telemetry behavior, and this tool does not send, receive, or influence any traffic through it — the page it displays is 100% local files (`viewer/`), vendored offline, with no remote references.

## Network requirement
None. The tool works correctly with no internet connection at all, and is tested that way.
