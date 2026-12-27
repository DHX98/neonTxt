<p align="center">
  <img src="src/app.svg" width="96" height="96" alt="neonTxt icon" />
</p>

<h1 align="center">neonTxt</h1>

<p align="center">
  Lightweight minimalist Windows <code>.txt</code> editor with single-copy dual indexing (date + AI category), Chinese Pinyin fuzzy search, and Antigravity auto-archiving.
</p>

---

## Why neonTxt

Everyday temporary `.txt` files (daily work logs, throwaway prompts, troubleshooting snippets) quickly turn Windows Notepad into dozens of cluttered tabs and scatter files across the Desktop.

`neonTxt` solves this without heavy runtimes or proprietary lock-in:

- **Native ~180 KB Windows WPF executable** — zero Electron, zero browser engine, zero `System.Web` / `VisualBasic` overhead, works on both Windows x64 and ARM64 with built-in `.NET Framework 4.x` + CLR MultiCore JIT.
- **Zero tab explosion & instant auto-save** — open `neonTxt` to start a clean draft immediately; typing auto-saves asynchronously to `inbox/` after 350 ms with O(1) incremental list refresh, and empty drafts never leave junk files behind.
- **Desktop `.txt` habit friendly** — double-click any external `.txt` to edit in place like Notepad; Desktop temporary `.txt` files offer one-click inbox adoption (or optional automatic adoption in Settings).
- **Single-copy dual index (NTFS hard links)** — archived notes are organized simultaneously under:
  - `archive/by_category/<Category>/<YYYY-MM-DD>_<Title>.txt`
  - `archive/by_date/<YYYY-MM>/<YYYY-MM-DD>/<Category>_<Title>.txt`
  Both paths reference the exact same physical file on disk (`nlink=2`, 0 extra storage). Editing either path updates the same file.
- **Instant multi-signal fuzzy search (`Ctrl+K`)** — ~1.3 ms per query across 500 notes; supports multi-term queries, batch GB2312 Pinyin initials (e.g. `rb` matches `日报`), subsequence matching, zero-allocation typo-tolerant bigrams, virtualized list scrolling, and inline body snippets.
- **Optional Antigravity AI archiving** — click **`✦ AI 归档`** (always shows a quota confirmation dialog with model & file checklist first) or pair with a daily Antigravity scheduled automation. Core editing, dual indexing, and fuzzy search work 100% offline.
- **Minimalist dual theme** — Warm Paper light theme & OLED-friendly Obsidian Ink dark theme, slim custom scrollbars, `Segoe Fluent Icons`, and one-click `Sans / Mono` font toggle.

---

## Quick Start (Windows 10 / 11, x64 & ARM64)

### Option A: Download Prebuilt Release (Recommended for Intranet / Air-Gapped Machines)

1. Download `neonTxt-v1.1.0-win.zip` from [GitHub Releases](https://github.com/DHX98/neonTxt/releases).
2. Extract to any folder (e.g. `D:\Tools\neonTxt`).
3. Double-click `neonTxt.exe` to start immediately.
4. *(Optional)* Create Desktop shortcut and register as a Windows `.txt` default app candidate:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\install_desktop_and_assoc.ps1 -RegisterDefaultCandidate -OpenTxtChooser
   ```
   Select **neonTxt** → **Always (始终)** in the Windows dialog.

### Option B: Build from Source (Zero SDK Download Needed)

Windows ships with `.NET Framework 4.x` (`csc.exe`), so you can compile offline in ~2 seconds:

```powershell
git clone https://github.com/DHX98/neonTxt.git
cd neonTxt
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

On air-gapped machines without Edge headless, run `.\build.ps1 -SkipIconRender` to reuse the checked-in `src\app.ico`.

---

## Notes Directory Layout

Default notes root is `%USERPROFILE%\Documents\neonTxt`. You can change it inside **Settings**, via the `NEONTXT_NOTES_ROOT` environment variable, or by placing a portable `neonTxt.config.json` next to `neonTxt.exe`:

```json
{
  "NotesRoot": "D:\\MyNotes"
}
```

Directory structure:

```text
<NotesRoot>/
├── inbox/                                   # Active & unarchived temporary .txt files
├── archive/
│   ├── by_category/<Category>/              # Canonical single file (<=8-char category & title)
│   │   └── 2026-12-27_DailyLog.txt
│   └── by_date/2026-12/2026-12-27/          # NTFS hard link to the exact same file (0 extra copy)
│       └── Daily_DailyLog.txt
├── digests/                                 # Daily Markdown summaries (YYYY-MM-DD_每日总结.md)
└── .meta/                                   # Search metadata index.json & archive_log.jsonl
```

---

## Optional: Antigravity Daily Auto-Archive

1. **Manual trigger**: Requires Node.js (v18+) and local `agy` CLI. Click **`✦ AI 归档`** in the top bar, confirm the file list and model in the modal, and archive on demand.
2. **Daily scheduled automation (Antigravity)**: Create a scheduled sidecar at `~/.gemini/config/sidecars/daily-neontxt-archive/sidecar.json` pointing `apply_plan.mjs` at your `<NotesRoot>` (replace `<INSTALL_DIR>` and `<NOTES_ROOT>`):

```json
{
  "builtin": "schedule",
  "args": [
    "CRON_TZ=Asia/Shanghai 0 23 * * *",
    "agentapi",
    "new-conversation",
    "--model=flash",
    "--",
    "Inspect <NOTES_ROOT>\\inbox for non-empty .txt files. If empty, stop. Otherwise classify each file with freeform <=8-char category and <=8-char title per <INSTALL_DIR>\\scripts\\classification_schema.json, save plan to <NOTES_ROOT>\\.meta\\pending_plan.json, and run: node <INSTALL_DIR>\\scripts\\apply_plan.mjs --notes-root <NOTES_ROOT> --plan <NOTES_ROOT>\\.meta\\pending_plan.json --source scheduled --model flash --cleanup-plan"
  ],
  "restart_policy": "always",
  "display_name": "Daily neonTxt Archive"
}
```

---

## Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Ctrl+N` | New blank draft (lazy auto-save to `inbox/`) |
| `Ctrl+Shift+N` | Open an independent side-by-side window |
| `Ctrl+K` / `Ctrl+P` | Focus global fuzzy search (title, Pinyin, category, date, body) |
| `Ctrl+B` | Toggle left dual-index sidebar |
| `Ctrl+F` | In-file find and replace |
| `Ctrl+O` | Open any local `.txt` / `.md` / `.log` file |
| `Ctrl+S` | Save immediately |
| `Ctrl+Wheel` / `Ctrl+±` | Adjust editor font size |

---

## Uninstall Windows Registration

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\install_desktop_and_assoc.ps1 -Uninstall
```

This removes the Desktop shortcut and per-user `HKCU` registry entries without touching any notes.

## License

[MIT](LICENSE)
