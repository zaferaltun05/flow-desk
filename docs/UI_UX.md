# FlowDesk — UI and UX

**Identity: the drafting table.** A technical drawing sheet where work is laid out left to right.

| Token | Dark | Light |
|---|---|---|
| Sheet | `#14161F` | `#F4F1EA` |
| Panel | `#1C1F2B` | `#FFFDF8` |
| Line | `#333849` | `#D8D2C4` |
| Text | `#ECEAF2` | `#1D2030` |
| Accent (coral) | `#FF7A59` | `#BB3A1A` |
| Success / danger | `#5CC8A1` / `#FF6B7A` | `#1C7A57` / `#B3243A` |

Type: Bahnschrift for headings and node titles (ships with Windows, technical-drawing character), Segoe UI for text, Cascadia Mono or Consolas for code. Node families differ by a symbol and a colour bar, never by colour alone.

**Logo:** two offset nodes joined by one coral line that turns once.

## Screens
1. **Workflows** — list with last result, trigger state, run button; templates; import.
2. **Editor** — palette left, sheet centre, inspector right, run console below.
3. **History** — runs, steps, output.
4. **Settings** — language, theme, tray, Python path, default limits, data folder.
5. **First-use guide** — three steps on a sample workflow.

Each screen has empty, loading and error states. A running node pulses its border (disabled by reduced-motion). The approval dialog lists sensitive actions in plain words.

Keyboard: `Tab` through nodes, arrows move, `Enter` opens the inspector, `Del` removes, `Ctrl+Z/Y`, `Ctrl+D`, `Ctrl+S`, `F5` run, `F6` dry run, `F10` step, `C` connects from the focused node.
