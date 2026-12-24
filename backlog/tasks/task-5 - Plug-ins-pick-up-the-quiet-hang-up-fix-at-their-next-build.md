---
id: TASK-5
title: Plug-ins pick up the quiet hang-up fix at their next build
status: To Do
assignee: []
created_date: '2026-12-24T14:17:40Z'
labels:
  - kit
dependencies: []
ordinal: 5000
---

## Description

<!-- SECTION:DESCRIPTION:BEGIN -->
Asked by: Suite-Resource-Lead, with the owner's yes to merge (December 24). Fix found by Stair Planner (their TASK-31).
Commit a81dbc9 stops a normal hang-up being logged as 'Pipe is broken'. Each plug-in that pins AcadBridgeKit moves its pin at its next build. Stair Planner tested it: 5 of 5 with the fix, 0 of 5 without. Not yet checked in AutoCAD.
<!-- SECTION:DESCRIPTION:END -->
