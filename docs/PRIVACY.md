# Privacy

- No account, telemetry, update check or crash report.
- The network is used only when an HTTP or download step of a workflow runs, and only to the address in that step (and its redirects). Scripts that you write can of course do more.
- Everything is stored in one SQLite file in the data folder: workflows, settings, approvals and history. The `webview` folder next to it is the cache of the interface.
- History keeps step output unless *Store step output in the history* is off. Request headers and bodies are never written to it. **Clear history** deletes all runs; at most 1,000 runs are kept.
- Workflows are not encrypted. A key typed into a header can be read by anyone who can read your files.
