# Publishing notes

Published at <https://github.com/zaferaltun05/flow-desk>. First release: [v1.0.0](https://github.com/zaferaltun05/flow-desk/releases/tag/v1.0.0).

- **Repository name:** `flow-desk`
- **Description:** Visual workflow automation for Windows with dry runs, content-bound approval and step-by-step debugging. Local, no account.
- **Topics:** `automation` `workflow` `workflow-engine` `no-code` `windows` `dotnet` `csharp` `webview2` `sqlite` `desktop-app`
- **Technologies:** C#, .NET 10, WinForms, WebView2, JavaScript (ES modules), SQLite, xUnit

**Highlights**
- Workflow engine with nested loops, sub-workflows, retries, error branches and hard limits
- Dry run that walks the same graph as the real run
- Approval tied to a SHA-256 of the workflow content
- Node editor written without libraries, tested in the real window

**Portfolio text**
FlowDesk automates repeating work on Windows: sorting files, calling web services, running scripts on a schedule. Its difference is trust. Every workflow can be rehearsed first, and nothing that changes the computer runs before the user has approved that exact content.

**Summary for applications**
Designed and built a desktop workflow engine and visual editor in C# and JavaScript. Handled asynchronous execution with cancellation and time budgets, Windows Job Objects for reliable process cleanup, SQLite persistence, and injection-safe script execution. Covered by unit, integration and real-window tests.
