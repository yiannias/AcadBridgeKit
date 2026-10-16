# AcadBridgeKit project agreements

- MIT. Never depends on a product (Layer Herder, HatchManager) or an `sdb_*` crate; never takes in GPL code.
- Product-agnostic: no layer- or hatch-specific messages here. Each product registers its own handlers and pipe name.
- C# ships as source (`.projitems`), compiled `internal` into each plug-in — never as a shared DLL.
- Changes are additive and backward-compatible, and pushed in the same sitting. Products pin a commit; bumping a pin is a deliberate commit in the product.
- No agent launches or drives AutoCAD; in-AutoCAD checks are run by Chris.
- Design: SpatialDrawingBoard `docs/superpowers/specs/2026-10-16-hatchmanager-shared-hatch-kit-design.md` §2.
