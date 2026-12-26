# AcadBridgeKit

Shared plumbing for AutoCAD plug-ins whose UI is a Rust/egui window: a named-pipe JSON bridge, an owned-window launcher, active-drawing tracking, ribbon/menu setup, and multi-era (.NET 4.8 / 8 / 10) packaging.

Extracted from [Layer Herder](https://github.com/yiannias/LayerHerder) for HatchManager. MIT licensed.

- `rust/acad_bridge` — Rust crate: named-pipe JSON client, owned-window attach, launch arguments, event feed. Generic over the product's request/response types. Consumed by git rev pin (or a path during development).
- `csharp/AcadBridgeKit.projitems` + `csharp/AcadBridge/` — C# **source**, compiled into each plug-in as `internal` types. Not a DLL: two plug-ins shipping different versions of one assembly into the same AutoCAD process would collide. A product sets its pipe name, product name, window executable, close guard and fingerprint hook at startup.
- `templates/Product.csproj` — multi-target (net48 / net8.0-windows / net10.0-windows) project template that imports the shared source.
- `templates/Package-AcadBundle.ps1` — packaging helper: copies each era's DLLs and the window exe into the bundle.

Each product keeps its own pipe name and `%APPDATA%` folder.

## Sharing a Menu and Ribbon Panel

- Agree on `MenuTitle`, `FallbackMenuTitle`, and `PanelTitle` across the participating plug-ins. Choose shared and fallback menu titles that differ from every menu title used by any older release of any participating plug-in. An older release can rewrite the first item of a menu with its own title. Pass the new menu titles as displayed, without mnemonic markers, and use a panel title distinct from the products' legacy panel titles.
- Call `SharedMenu.Setup(options, install: true)` with a `SharedMenuOptions` that supplies those menu titles, your item label, your AutoCAD command name, and an `Order` from 0 to 9999. Give your product's retired menu titles in `LegacyMenuTitles` with their original case and mnemonic markers. If your product changed command names, list the old names in `LegacyCommandNames`. Call with `install: false` to remove your item and retire those menus.
- Call `SharedPanel.Setup(options)` with a `SharedPanelOptions` that supplies the shared panel title, the same order, and the usual ribbon button fields. Use the menu's `CommandName` for `ButtonName` so both surfaces sort the same way. Command names must remain distinct after replacing punctuation with underscores and ignoring case. Retry ribbon setup when it returns `false`.
- Call both `SharedMenu.Setup` and `SharedPanel.Setup` again after a workspace switch and once more shortly after startup. The startup retry lets a plug-in that found the menu untagged join it once a tag is in place.

Status: being built. Layer Herder is the first consumer (its migration follows the kit). Installer template is not yet included.
