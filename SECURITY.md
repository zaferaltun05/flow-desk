# Security — FlowDesk

FlowDesk runs programs and scripts that the user puts into a workflow. The main risk is running something the user did not intend.

| Threat | Protection |
|---|---|
| Command injection through file names or variables | Arguments are passed as a list; script code never receives substituted text, only environment variables |
| Hostile imported workflow | Size and count limits, strict schema, trigger off, no approval; sensitive actions are listed before the first run |
| Path traversal | Rename accepts a file name only; paths are normalised and drive roots, Windows and profile roots are refused for delete and move |
| Accidental data loss | Delete uses the Recycle Bin, no silent overwrite, dry run |
| Endless loops, resource use | Step, time, depth and output limits; processes in a Job Object |
| XSS in the interface | Text is set with `textContent`; strict Content-Security-Policy; navigation is locked to the app page |
| Leaking keys to another server | Only http and https; user headers are dropped when a redirect leaves the host; no redirect from https to http; a value cannot add a header |
| Data leakage | No telemetry; request headers and bodies are not written to the history; history may contain script output and can be cleared or switched off per workflow |

Please report vulnerabilities privately through GitHub Security Advisories once the repository is public.

## Reporting

Please use *Report a vulnerability* in the Security tab of the repository, not a public issue. Only the latest version is supported.
