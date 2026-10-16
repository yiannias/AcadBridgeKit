# AcadBridgeKit

Shared plumbing for AutoCAD plug-ins whose UI is a Rust/egui window: a named-pipe JSON bridge, an owned-window launcher, active-drawing tracking, ribbon/menu setup, and multi-era (.NET 4.8 / 8 / 10) packaging.

Extracted from [Layer Herder](https://github.com/yiannias/LayerHerder) for HatchManager. MIT licensed.

- `rust/acad_bridge` — Rust crate: named-pipe JSON client, owned-window attach, launch arguments, event feed. Generic over the product's request/response types. Consumed by git rev pin (or a path during development).
- `csharp/AcadBridgeKit.projitems` + `csharp/AcadBridge/` — C# **source**, compiled into each plug-in as `internal` types. Not a DLL: two plug-ins shipping different versions of one assembly into the same AutoCAD process would collide. A product sets its pipe name, product name, window executable, close guard and fingerprint hook at startup.
- `templates/Product.csproj` — multi-target (net48 / net8.0-windows / net10.0-windows) project template that imports the shared source.
- `templates/Package-AcadBundle.ps1` — packaging helper: copies each era's DLLs and the window exe into the bundle.

Each product keeps its own pipe name and `%APPDATA%` folder.

Status: being built. Layer Herder is the first consumer (its migration follows the kit). Installer template is not yet included.
