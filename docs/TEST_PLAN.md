# FlowDesk — Test Plan

| Level | Scope |
|---|---|
| Unit | Template, conditions, validation, schedule calculation, hash of approvals |
| Engine | Branches, nested loops, sub-workflows, retry, error branch, budget, cancel, step mode |
| Integration | Real temporary files, real PowerShell/CMD/Python processes, SQLite reopen, file watcher |
| Security | Injection through file names, traversal in rename, import of hostile files, process tree ends on stop |
| UI | Real window through WebView2 remote debugging: create, connect, run, dry run, debug, language, theme |
| Performance | 100,000 simple steps, 200-node canvas, memory after 1,000 runs |
| Release | Zip opened in an empty folder, started, sample workflow executed, closed, reopened |

Keyboard and mouse actions are tested against a window that the test itself opens.
