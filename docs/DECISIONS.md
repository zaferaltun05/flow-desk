# Decisions

| Date | Decision | Reason |
|---|---|---|
| 2026-12-22 | .NET 10, WinForms and WebView2 | Tray, Win32 input and Job Objects are needed; the canvas is easier in HTML |
| 2026-12-22 | Plain ES modules, no TypeScript or npm | About 800 lines of interface code; no build step and no supply chain |
| 2026-12-22 | Values reach scripts only as environment variables | Rules out command injection by design instead of escaping |
| 2026-12-22 | Approval is bound to a hash of the content | A name or a one-time "trust" flag would survive edits and imports |
| 2026-12-23 | HTTP steps follow redirects by hand | `HttpClient` would forward custom headers such as `X-Api-Key` to another host |
| 2026-12-23 | Request headers and bodies are left out of the history | They often hold keys |
