# FlowDesk — Architecture

```
WebView2 page (HTML, CSS, ES modules)          canvas, inspector, history, guide
        │  JSON messages {id, method, params}  (no local web server)
FlowDesk.App (WinForms)                        window, tray, bridge, dialogs, Win32 actions
        │  interfaces
FlowDesk.Core (net10.0-windows, no UI)         model, validation, engine, nodes, triggers, storage
        │
SQLite file in the data folder
```

## Core parts
- `Model`: immutable-by-convention DTOs, JSON with a `format` version.
- `Validation`: runs before every start; returns node-bound problems with message keys.
- `NodeCatalog`: one definition per node type: fields, ports, sensitivity. The UI builds its palette and inspector from it, so a node cannot exist in only one layer.
- `Engine`: walks the graph from the start node. A loop node runs its `body` branch until that branch ends, then continues at `out`. One run is one sequential task; several runs may be active, one per workflow.
- `RunBudget`: shared by a run and its sub-workflows: steps, wall time, depth, output bytes.
- `Template`: replaces `{{name}}` with variable values. It is text replacement only; there is no expression evaluation.
- `Http`, `JsonPath`: bounded requests and downloads, redirect rules, value lookup.
- `Store`: workflows, runs, steps, approvals, settings.
- `TriggerHost`: one timer and file watchers for enabled triggers.

## Script execution
Code is written to a new private temporary file and passed as a file argument; it is never joined into a command line. **Variables are not substituted into code.** They are passed as environment variables (`FLOW_name`), so a file name cannot become a command. The process belongs to a Job Object and ends with the run.

## Decisions
| Decision | Reason |
|---|---|
| .NET 10 + WinForms + WebView2 | Win32 input, tray and Job Objects are needed; the canvas is easier and better looking in HTML |
| Plain ES modules instead of TypeScript | No build step and no npm dependency for about 800 lines; revisit if the UI grows |
| SVG edges with HTML nodes | Text input, focus and accessibility come from the platform |
| In-app scheduler instead of Task Scheduler | No system change; limitation is documented |
