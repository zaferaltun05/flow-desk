# FlowDesk — Acceptance Criteria

| ID | Requirement | Criterion |
|---|---|---|
| AC-01 | FR-01 | A workflow with 3 connected nodes is built by mouse and by keyboard only, saved, and is identical after restart; undo restores a deleted node with its connections |
| AC-02 | FR-02 | Copy, move, rename, delete and write are verified on real files; delete lands in the Recycle Bin; existing targets are never overwritten unless chosen |
| AC-03 | FR-03 | A program starts and is closed; a missing program gives a readable error |
| AC-04 | FR-04 | Typed Turkish text and a shortcut arrive in a test window |
| AC-05 | FR-05 | The next run time is correct for interval, daily, weekly and across a daylight-saving change |
| AC-06 | FR-06 | A new file starts exactly one run after it stops changing |
| AC-07 | FR-07 | Each language returns output and exit code; a file named `a & calc.txt` cannot inject a command |
| AC-08 | FR-08 | Nested loops with a condition give the expected sequence |
| AC-09 | FR-09 | A sub-workflow receives and returns variables; self-call stops at the depth limit |
| AC-10 | FR-10 | History shows every step after restart |
| AC-11 | FR-11, FR-12 | A breakpoint pauses before the node, variables are visible, step runs exactly one node, stop ends a running script within 2 s |
| AC-12 | FR-13 | A dry run of the file template changes no file and lists each action |
| AC-13 | FR-14 | A sensitive workflow does not run before approval; editing it invalidates the approval; triggers never bypass it |
| AC-14 | FR-15, FR-16 | Every template validates; export then import gives an equal workflow without approval and with its trigger off |
| AC-15 | FR-17 | A step that fails twice and then succeeds is recorded with 3 attempts; the error branch runs after the last failure |
| AC-16 | FR-18 | `while true` ends at the step limit with a clear message |
| AC-18 | FR-20 | A request sends method, headers and body to a real server; an error status is retried; a redirect to another host gets no user headers; a broken download leaves no file |
| AC-17 | FR-19 | No missing translation key; both themes meet WCAG AA for text; no clipped Turkish label at 1000×640 |
