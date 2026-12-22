# Contributing

1. Install the .NET 10 SDK (and Node 22+ for the window test).
2. `dotnet test` must pass. For interface changes run `node tests/ui/smoke.mjs` as well.
3. A new kind of step needs: an entry in `NodeCatalog`, a branch in `Actions` that also respects dry runs, texts in **both** language files, and a test. Mark it `Sensitive` if it changes anything outside the workflow.
4. Never put variable values into script code or a command line. Never insert text into the page as HTML.
5. Keep commits small and describe why.

Report bugs with the exported workflow (remove private paths and headers) and the error text from the history.
