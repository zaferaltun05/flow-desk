# FlowDesk — Project Specification

FlowDesk is a local, visual, no-code automation studio for Windows. Users connect nodes on a canvas; FlowDesk runs them, explains what it is about to do, and records what happened.

## Audience and problem
- Office workers, small businesses, creators and IT staff who repeat the same file, program and typing steps every day.
- Existing options are either cloud services with accounts (Zapier, Make), tied to one vendor ecosystem (Power Automate Desktop), or need scripting (AutoHotkey, Task Scheduler). None shows a full preview of file changes before a run.

## What is different
1. **Preview first.** A dry run walks the same graph and lists every action without performing it.
2. **Trust is tied to content.** Approval of a sensitive workflow is bound to a hash of its content; any edit or import asks again.
3. **Bounded by design.** Step, time, loop and call-depth limits always apply.
4. One portable folder, no account, no service. The network is used only by HTTP steps.

## Functional requirements
| ID | Requirement |
|---|---|
| FR-01 | Drag-and-drop node editor: add, move, connect, delete, duplicate, undo/redo, pan, zoom, keyboard use |
| FR-02 | File and folder actions: copy, move, rename, delete to Recycle Bin, create folder, list, read and write text |
| FR-03 | Start and close programs |
| FR-04 | Keyboard and mouse actions: type text, press shortcut, click, move |
| FR-05 | Schedules: every N minutes, daily, weekly (while FlowDesk runs, including in the tray) |
| FR-06 | File change trigger with name filter and settle time |
| FR-07 | Run PowerShell, CMD and Python code |
| FR-08 | Conditions, loops (repeat, for each, while) and variables |
| FR-09 | Sub-workflows with input and output variables |
| FR-10 | Run history with per-step result, duration and output |
| FR-11 | Live debugging: current node, variables, breakpoints |
| FR-12 | Step-by-step execution, pause, resume, stop |
| FR-13 | Dry run with action preview |
| FR-14 | Approval for sensitive actions |
| FR-15 | Ready-made templates |
| FR-16 | Import and export as a readable JSON file |
| FR-17 | Controlled retry: count, delay, exponential back-off, error branch |
| FR-18 | Protection against endless loops and resource exhaustion |
| FR-20 | HTTP requests with method, headers and body, downloads, and reading values from JSON |
| FR-19 | Turkish and English, light and dark theme, first-use guide, tray operation |

## Technical requirements
Windows 10 1809+ / 11 x64, WebView2 Runtime (part of Windows 11 and current Windows 10), no administrator rights. Python nodes need a Python installation chosen by the user.

## Data model
- **Workflow**: `id, name, description, nodes[], edges[], variables[], trigger, limits`
- **Node**: `id, type, x, y, props, retries, retryDelaySeconds, timeoutSeconds, breakpoint`
- **Edge**: `from, port, to` — ports `out`, `true`, `false`, `body`, `error`
- **Run**: `id, workflowId, mode (run | dry), trigger, startedAt, durationMs, status, error`
- **Step**: `runId, index, nodeId, type, summary, status, attempt, durationMs, output`
- **Approval**: `workflowId, contentHash, approvedAt`

## User scenarios
1. A user sorts the Downloads folder: picks the template, chooses the folder, runs a dry run, reads the list, approves, runs.
2. A shop owner has a watched folder: each new CSV is copied to an archive folder with a date in its name.
3. A support technician steps through a failing workflow, sees the variable that is empty, fixes it, runs again.

## Error scenarios
Missing file, locked file, access denied, program not found, script exit code other than 0, script timeout, Python not installed, node without required value, connection to a deleted node, sub-workflow deleted or calling itself, corrupt or newer import file, database locked, app closed during a run.

## Performance targets
| Metric | Target |
|---|---|
| Cold start to usable window | < 3 s |
| Engine overhead per simple node | < 1 ms |
| Canvas with 200 nodes | drag at 50+ fps |
| Idle in tray | < 1 % CPU, < 150 MB private memory excluding WebView2 |

## Hardware and distribution
Any x64 PC with 4 GB RAM; no GPU. Portable zip (self-contained). No installer in 1.0.
