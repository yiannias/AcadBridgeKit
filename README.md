# AcadBridgeKit

Shared plumbing for AutoCAD plug-ins whose UI is a Rust/egui window: a named-pipe JSON bridge, an owned-window launcher, active-drawing tracking, ribbon/menu setup, and multi-era (.NET 4.8 / 8 / 10) packaging.

Extracted from [Layer Herder](https://github.com/yiannias/LayerHerder) for HatchManager. MIT licensed.

- `rust/acad_bridge` — Rust crate: pipe client, launch arguments, event feed. Consumed by git rev pin.
- `csharp/` — C# **source** (a shared `.projitems`), compiled into each plug-in as `internal` types. Not a DLL: two plug-ins shipping different versions of one assembly into the same AutoCAD process would collide.

Status: skeleton. Contents land with HatchManager's Plan 3 (`SpatialDrawingBoard/docs/superpowers/specs/2026-10-16-hatchmanager-shared-hatch-kit-design.md` §2).
