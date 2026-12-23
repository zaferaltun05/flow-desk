<p align="center"><img src="assets/logo.svg" width="88" alt=""></p>
<h1 align="center">FlowDesk</h1>
<p align="center">A visual automation studio for Windows that shows what it will do before it does it.</p>
<p align="center"><a href="README.tr.md">Türkçe</a> · <a href="docs/USER_GUIDE.md">User guide</a> · <a href="docs/ARCHITECTURE.md">Architecture</a></p>

![Editor with a dry run](docs/screenshots/editor-dark-en.png)

## Why

Sorting downloads, archiving a report, checking whether a site answers: small jobs that repeat every day. Cloud automation services need an account and your data. Scripts need a programmer. And few tools answer the question that matters before a file is moved: *what exactly is going to happen?*

FlowDesk is a local program. You connect steps on a sheet, a **dry run** lists every action without touching anything, and a workflow that changes files, starts programs or sends data runs only after you **approve its exact content**. Edit or import it, and it asks again.

## Features

- **Drag-and-drop editor** with undo, multi-select, zoom and full keyboard use
- **31 kinds of step**: files and folders, HTTP requests, downloads, JSON, programs, PowerShell / CMD / Python, keyboard and mouse, clipboard, notifications
- **Conditions, loops, variables** and workflows that call other workflows
- **Automatic start**: interval, daily, weekly, or when a file arrives
- **Error handling**: retries with exponential back-off, time limits, and a separate branch for failures
- **Debugging**: breakpoints, single steps, live values
- **History** of every run and step in a local SQLite file
- **Import and export** as readable JSON; imported workflows are never trusted automatically
- English and Turkish, dark and light theme

## Install

Requires Windows 10 (1809) or 11, x64, and the WebView2 Runtime, which is part of current Windows versions.

Download the ZIP from the [releases page](https://github.com/zaferaltun05/flow-desk/releases), compare it with `SHA256SUMS.txt`, unpack it and start `FlowDesk.exe`. Or build the package yourself:

```powershell
git clone https://github.com/zaferaltun05/flow-desk.git
cd flow-desk
./build.ps1          # tests, then releases/<version>/FlowDesk-<version>-win-x64.zip
```

The executable is not code-signed, so SmartScreen may show a warning.

## Example: note when a site is down

1. Choose the template **Watch a website and note outages**.
2. Set the variable `site` to your address.
3. Press **Dry run**. Nothing is sent or written; the list shows the request.
4. Turn on **Automatic start** and approve.

Every 15 minutes FlowDesk requests the page. After two failed retries it shows a notification and appends a line to `site-outages.txt`.

## Development

```powershell
dotnet test                                   # unit and integration tests
dotnet run --project src/FlowDesk.App
node tests/ui/smoke.mjs                       # drives the real window (Node 22+)
```

.NET 10 · C# · WinForms · WebView2 · plain ES modules · SQLite · xUnit. The interface has no npm dependency and no build step. See [ARCHITECTURE](docs/ARCHITECTURE.md) and [CONTRIBUTING](CONTRIBUTING.md).

## Security and privacy

No account and no telemetry. The network is used only by the HTTP steps of your own workflows. Script code never receives values as text, so a file called `a & calc.txt` cannot become a command. Details: [SECURITY](SECURITY.md), [PRIVACY](docs/PRIVACY.md), [known limitations](docs/KNOWN_LIMITATIONS.md).

## How it was made

FlowDesk was developed with AI coding agents (Claude Code and Antigravity) under human direction. An agent that did not write the code reviewed it; see [docs/REVIEW.md](docs/REVIEW.md).

## Licence

[MIT](LICENSE). Third-party components: [THIRD_PARTY_NOTICES](THIRD_PARTY_NOTICES.md).
