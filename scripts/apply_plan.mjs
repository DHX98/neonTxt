#!/usr/bin/env node
/**
 * Deterministic neonTxt dual-index archive applier.
 *
 * Storage invariant: EVERY archived .txt exists physically ONCE on disk.
 *   1) Canonical category path: archive/by_category/<category>/<YYYY-MM-DD>_<title>.txt
 *   2) Date index hard link:    archive/by_date/<YYYY-MM>/<YYYY-MM-DD>/<category>_<title>.txt
 * Both paths reference the exact same NTFS inode (fs.linkSync, zero extra disk copy).
 */

import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const DEFAULT_NOTES_ROOT =
  process.env.NEONTXT_NOTES_ROOT || path.join(os.homedir(), "Documents", "neonTxt");
const MAX_LABEL_CHARS = 8;

function parseArgs(argv) {
  const opts = {
    notesRoot: DEFAULT_NOTES_ROOT,
    planPath: null,
    source: "manual",
    model: "",
    date: null,
    dryRun: false,
    cleanupPlan: false,
  };
  for (let i = 2; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--notes-root" && argv[i + 1]) {
      opts.notesRoot = argv[++i];
    } else if (arg === "--plan" && argv[i + 1]) {
      opts.planPath = argv[++i];
    } else if (arg === "--source" && argv[i + 1]) {
      opts.source = argv[++i];
    } else if (arg === "--model" && argv[i + 1]) {
      opts.model = argv[++i];
    } else if (arg === "--date" && argv[i + 1]) {
      opts.date = argv[++i];
    } else if (arg === "--dry-run") {
      opts.dryRun = true;
    } else if (arg === "--cleanup-plan") {
      opts.cleanupPlan = true;
    }
  }
  return opts;
}

function getBeijingDateParts(dateObj = new Date()) {
  const fmt = new Intl.DateTimeFormat("en-CA", {
    timeZone: "Asia/Shanghai",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: false,
  });
  const parts = Object.fromEntries(fmt.formatToParts(dateObj).map((p) => [p.type, p.value]));
  const hour = parts.hour === "24" ? "00" : parts.hour;
  return {
    date: `${parts.year}-${parts.month}-${parts.day}`,
    time: `${hour}:${parts.minute}:${parts.second}`,
    iso: `${parts.year}-${parts.month}-${parts.day}T${hour}:${parts.minute}:${parts.second}+08:00`,
  };
}

function sanitizeLabel(raw, fallback, maxLen = MAX_LABEL_CHARS) {
  const text = String(raw || "")
    .replace(/[\\/:*?"<>|\r\n\t]/g, "")
    .replace(/^[.\s_-]+|[.\s_-]+$/g, "")
    .replace(/\s+/g, "");
  const chars = Array.from(text);
  const sliced = chars.slice(0, maxLen).join("").trim();
  if (!sliced || /^(con|prn|aux|nul|com[1-9]|lpt[1-9])$/i.test(sliced)) {
    return fallback;
  }
  return sliced;
}

function extractDateFromFilename(filename, fallbackDate) {
  const m = String(filename || "").match(/(\d{4}-\d{2}-\d{2})/);
  return m ? m[1] : fallbackDate;
}

function ensureDirs(notesRoot) {
  for (const sub of [
    "inbox",
    path.join("archive", "by_category"),
    path.join("archive", "by_date"),
    "digests",
    ".meta",
  ]) {
    fs.mkdirSync(path.join(notesRoot, sub), { recursive: true });
  }
}

function loadIndex(indexPath) {
  if (!fs.existsSync(indexPath)) {
    return { version: 2, updatedAt: "", entries: {} };
  }
  try {
    const parsed = JSON.parse(fs.readFileSync(indexPath, "utf8"));
    if (parsed && typeof parsed === "object" && parsed.entries && typeof parsed.entries === "object") {
      parsed.version = 2;
      return parsed;
    }
  } catch {
    // Recreate corrupted index safely
  }
  return { version: 2, updatedAt: "", entries: {} };
}

function writeAtomic(filePath, content) {
  const tmpPath = `${filePath}.tmp.${process.pid}.${Date.now()}`;
  fs.writeFileSync(tmpPath, content, "utf8");
  fs.renameSync(tmpPath, filePath);
}

function moveFileSafe(srcPath, destPath) {
  try {
    fs.renameSync(srcPath, destPath);
  } catch (err) {
    if (err && err.code === "EXDEV") {
      fs.copyFileSync(srcPath, destPath);
      fs.unlinkSync(srcPath);
    } else {
      throw err;
    }
  }
}

function chooseUniqueDest(dirPath, baseName) {
  let candidate = path.join(dirPath, `${baseName}.txt`);
  let seq = 2;
  while (fs.existsSync(candidate)) {
    candidate = path.join(dirPath, `${baseName}_${seq}.txt`);
    seq++;
  }
  return candidate;
}

function createHardLinkSafe(targetCanonicalPath, dateIndexDir, baseName) {
  fs.mkdirSync(dateIndexDir, { recursive: true });
  const linkPath = chooseUniqueDest(dateIndexDir, baseName);
  fs.linkSync(targetCanonicalPath, linkPath);
  return linkPath;
}

function readPlanInput(planPath) {
  let raw = "";
  if (planPath) {
    raw = fs.readFileSync(planPath, "utf8");
  } else {
    raw = fs.readFileSync(0, "utf8");
  }
  const trimmed = raw.trim();
  if (!trimmed) {
    throw new Error("Empty plan JSON input");
  }
  const fenceMatch = trimmed.match(/```(?:json)?\s*([\s\S]*?)```/i);
  const jsonText = fenceMatch ? fenceMatch[1].trim() : trimmed;
  return JSON.parse(jsonText);
}

function buildDigestSection(nowInfo, source, model, movedItems, dailySummary) {
  const lines = [];
  lines.push(`## ${nowInfo.time} UTC+8 归档批次（${source}${model ? ` / ${model}` : ""}，共 ${movedItems.length} 篇）`);
  lines.push("");
  if (dailySummary && dailySummary.trim()) {
    lines.push("### 摘要汇总");
    lines.push("");
    lines.push(dailySummary.trim());
    lines.push("");
  }

  const byCategory = new Map();
  for (const item of movedItems) {
    if (!byCategory.has(item.category)) byCategory.set(item.category, []);
    byCategory.get(item.category).push(item);
  }

  lines.push("### 双索引归档明细（单份原件 + 日期硬链接）");
  lines.push("");
  for (const [cat, list] of byCategory.entries()) {
    lines.push(`#### ${cat}`);
    for (const item of list) {
      const tagsStr = item.tags && item.tags.length ? ` \`[${item.tags.join(", ")}]\`` : "";
      lines.push(
        `- **${item.title}**（分类：\`${item.relDest}\` ｜ 日期：\`${item.dateIndexRelPath}\`）${tagsStr}：${item.summary || "无摘要"}`
      );
    }
    lines.push("");
  }

  return lines.join("\n");
}

function main() {
  const opts = parseArgs(process.argv);
  ensureDirs(opts.notesRoot);

  const plan = readPlanInput(opts.planPath);
  const items = Array.isArray(plan.items) ? plan.items : [];
  const dailySummary = typeof plan.daily_summary === "string" ? plan.daily_summary : "";

  const nowInfo = getBeijingDateParts();
  const digestDate = opts.date || nowInfo.date;
  const inboxDir = path.join(opts.notesRoot, "inbox");
  const byCategoryRoot = path.join(opts.notesRoot, "archive", "by_category");
  const byDateRoot = path.join(opts.notesRoot, "archive", "by_date");
  const digestsDir = path.join(opts.notesRoot, "digests");
  const metaDir = path.join(opts.notesRoot, ".meta");
  const indexPath = path.join(metaDir, "index.json");
  const logPath = path.join(metaDir, "archive_log.jsonl");

  const index = loadIndex(indexPath);
  const moved = [];
  const skipped = [];

  for (const rawItem of items) {
    if (!rawItem || typeof rawItem !== "object") continue;
    const origName = path.basename(String(rawItem.file || "").trim());
    if (!origName) continue;

    const srcPath = path.join(inboxDir, origName);
    if (!fs.existsSync(srcPath)) {
      skipped.push({ file: origName, reason: "not_found_in_inbox" });
      continue;
    }

    const stat = fs.statSync(srcPath);
    if (!stat.isFile()) {
      skipped.push({ file: origName, reason: "not_a_file" });
      continue;
    }

    const content = fs.readFileSync(srcPath, "utf8");
    if (!content.trim()) {
      skipped.push({ file: origName, reason: "empty_file" });
      continue;
    }

    const category = sanitizeLabel(rawItem.category, "未分类", MAX_LABEL_CHARS);
    const title = sanitizeLabel(rawItem.title, "临时笔记", MAX_LABEL_CHARS);
    const summary = String(rawItem.summary || "").replace(/\s+/g, " ").trim().slice(0, 120);
    const tags = Array.isArray(rawItem.tags)
      ? rawItem.tags
          .map((t) => sanitizeLabel(t, "", 12))
          .filter(Boolean)
          .slice(0, 5)
      : [];

    const noteDate = extractDateFromFilename(origName, digestDate);
    const yearMonth = noteDate.slice(0, 7);

    // 1. Canonical path under archive/by_category/<category>/<YYYY-MM-DD>_<title>.txt
    const categoryDir = path.join(byCategoryRoot, category);
    const destBase = `${noteDate}_${title}`;
    const destPath = opts.dryRun
      ? path.join(categoryDir, `${destBase}.txt`)
      : (fs.mkdirSync(categoryDir, { recursive: true }), chooseUniqueDest(categoryDir, destBase));

    // 2. Date index NTFS hard link under archive/by_date/<YYYY-MM>/<YYYY-MM-DD>/<category>_<title>.txt
    const dateDayDir = path.join(byDateRoot, yearMonth, noteDate);
    const dateLinkBase = `${category}_${title}`;
    let dateLinkPath = path.join(dateDayDir, `${dateLinkBase}.txt`);
    let hardLinked = false;

    const relDest = path.relative(opts.notesRoot, destPath).replace(/\\/g, "/");
    let dateIndexRelPath = path.relative(opts.notesRoot, dateLinkPath).replace(/\\/g, "/");

    if (!opts.dryRun) {
      moveFileSafe(srcPath, destPath);
      try {
        dateLinkPath = createHardLinkSafe(destPath, dateDayDir, dateLinkBase);
        dateIndexRelPath = path.relative(opts.notesRoot, dateLinkPath).replace(/\\/g, "/");
        hardLinked = true;
      } catch (linkErr) {
        // Never duplicate the file if hard link fails on an unusual filesystem; keep metadata date index cleanly
        dateIndexRelPath = "";
        hardLinked = false;
      }

      const oldRel = path.relative(opts.notesRoot, srcPath).replace(/\\/g, "/");
      delete index.entries[oldRel];
      index.entries[relDest] = {
        relPath: relDest,
        dateIndexRelPath,
        hardLinked,
        category,
        title,
        summary,
        tags,
        originalFile: origName,
        noteDate,
        archivedAt: nowInfo.iso,
        source: opts.source,
        charCount: content.length,
      };
    }

    moved.push({
      file: origName,
      category,
      title,
      summary,
      tags,
      noteDate,
      destPath,
      relDest,
      dateLinkPath: hardLinked ? dateLinkPath : "",
      dateIndexRelPath,
      hardLinked,
    });
  }

  let digestPath = null;
  if (moved.length > 0) {
    digestPath = path.join(digestsDir, `${digestDate}_每日总结.md`);
    const section = buildDigestSection(nowInfo, opts.source, opts.model, moved, dailySummary);
    if (!opts.dryRun) {
      if (fs.existsSync(digestPath)) {
        const existing = fs.readFileSync(digestPath, "utf8").trimEnd();
        writeAtomic(digestPath, `${existing}\n\n---\n\n${section}\n`);
      } else {
        const header = `# ${digestDate} 每日笔记总结\n\n`;
        writeAtomic(digestPath, `${header}${section}\n`);
      }

      index.updatedAt = nowInfo.iso;
      writeAtomic(indexPath, JSON.stringify(index, null, 2));

      const logEntry = {
        timestamp: nowInfo.iso,
        source: opts.source,
        model: opts.model,
        movedCount: moved.length,
        skippedCount: skipped.length,
        digestRelPath: path.relative(opts.notesRoot, digestPath).replace(/\\/g, "/"),
        items: moved.map((m) => ({
          file: m.file,
          category: m.category,
          title: m.title,
          noteDate: m.noteDate,
          relDest: m.relDest,
          dateIndexRelPath: m.dateIndexRelPath,
          hardLinked: m.hardLinked,
        })),
      };
      fs.appendFileSync(logPath, `${JSON.stringify(logEntry)}\n`, "utf8");
    }
  }

  if (opts.cleanupPlan && opts.planPath && !opts.dryRun && fs.existsSync(opts.planPath)) {
    try {
      fs.unlinkSync(opts.planPath);
    } catch {
      // Non-fatal cleanup error
    }
  }

  const result = {
    ok: true,
    dryRun: opts.dryRun,
    movedCount: moved.length,
    skippedCount: skipped.length,
    digestPath: digestPath ? path.relative(opts.notesRoot, digestPath).replace(/\\/g, "/") : null,
    moved,
    skipped,
  };
  process.stdout.write(`${JSON.stringify(result, null, 2)}\n`);
}

try {
  main();
} catch (err) {
  process.stderr.write(`apply_plan error: ${err && err.stack ? err.stack : String(err)}\n`);
  process.exit(1);
}
