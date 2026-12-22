# User guide

## Build a workflow
1. **Workflows → New workflow**, or pick a template.
2. Click a step on the left. It is placed after the selected step and connected to it. You can also drag it onto the sheet.
3. Fill in its settings on the right. **Insert value** adds a variable such as `{{file}}`.
4. To connect by hand, drag from a dot on the edge of a step to another step, or use **Connections** on the right.

| Dot | Followed when |
|---|---|
| Then | the step succeeded |
| If yes / If no | result of a condition |
| Each round | once per round of a loop; *Then* follows after the last round |
| If it fails | the step failed and all retries were used |

## Values
`{{name}}` is replaced by the value called *name*. Built in: `today`, `time`, `desktop`, `documents`, `downloads`. File steps store the new path in `lastPath`.

Filters change a value: `{{file|name}}`, `stem`, `ext`, `folder`, `upper`, `lower`, `trim`, `url` (safe inside an address), `json` (safe inside a JSON text).

Scripts do **not** use `{{name}}`. They receive environment variables: PowerShell `$env:FLOW_name`, CMD `!FLOW_name!`, Python `os.environ["FLOW_name"]`.

## HTTP and JSON
**HTTP request** stores the answer in `response` and the status code in `response_status`. A status of 400 or higher is a failure, so retries and *If it fails* apply. **Read JSON value** takes a path such as `items[0].name`; a list gives one line per item, ready for **For each**.

Headers are saved inside the workflow and in exported files. Do not share an export that contains a key.

## Try, approve, run
- **Dry run (F6)** walks through the workflow and lists the actions. Files are only read, nothing is sent.
- **Run (F5)** asks for approval if the workflow changes files, starts programs, sends requests or uses the keyboard and mouse. The approval belongs to exactly this content.
- **Step (F10)** runs one step at a time. *Pause before this step* sets a breakpoint. **Values** shows all variables.
- **Ctrl+Alt+F12** stops everything, from any program.

## Automatic start
Click an empty part of the sheet and choose **Automatic start**. It works while FlowDesk is open or in the notification area. A missed schedule is skipped; files that arrive during a run are queued.

## Keyboard
`Tab` next step · arrows move · `Enter` settings · `C` connections · `Del` delete · `Ctrl+D` duplicate · `Ctrl+Z` / `Ctrl+Y` · `Ctrl+S`

## Data
Workflows and history are in `%LOCALAPPDATA%\FlowDesk\flowdesk.db`. A folder named `data` next to `FlowDesk.exe` makes the installation portable.

## If something goes wrong
| Message | What to do |
|---|---|
| Python was not found | Choose `python.exe` in Settings |
| This location is protected | Windows, program folders and your profile root cannot be moved or deleted |
| Windows blocked keyboard and mouse input | The target program runs as administrator |
| Did not start automatically: approval is needed | Open the workflow, press Run and approve |
