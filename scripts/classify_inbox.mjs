#!/usr/bin/env node
/**
 * Calls local Antigravity CLI (`agy`) to classify and summarize non-empty .txt
 * files inside notes/inbox/, then applies the dual-index plan via apply_plan.mjs.
 */

import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const DEFAULT_NOTES_ROOT =
  process.env.NEONTXT_NOTES_ROOT || path.join(os.homedir(), "Documents", "neonTxt");
const DEFAULT_MODEL = "gemini-4-hydrogen-medium";
const SCHEMA_PATH = path.join(__dirname, "classification_schema.json");
const APPLY_PLAN_PATH = path.join(__dirname, "apply_plan.mjs");
const MAX_NOTE_CHARS = 3500;
const MAX_BATCH_PROMPT_CHARS = 16000;

function parseArgs(argv) {
  const opts = {
    notesRoot: DEFAULT_NOTES_ROOT,
    model: DEFAULT_MODEL,
    source: "manual",
    files: null,
    dryRun: false,
    agyPath: "agy",
    timeoutMs: 180000,
  };
  for (let i = 2; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--notes-root" && argv[i + 1]) {
      opts.notesRoot = argv[++i];
    } else if (arg === "--model" && argv[i + 1]) {
      opts.model = argv[++i];
    } else if (arg === "--source" && argv[i + 1]) {
      opts.source = argv[++i];
    } else if (arg === "--files" && argv[i + 1]) {
      opts.files = argv[++i]
        .split(",")
        .map((s) => path.basename(s.trim()))
        .filter(Boolean);
    } else if (arg === "--agy" && argv[i + 1]) {
      opts.agyPath = argv[++i];
    } else if (arg === "--timeout-ms" && argv[i + 1]) {
      opts.timeoutMs = Number(argv[++i]) || 180000;
    } else if (arg === "--dry-run") {
      opts.dryRun = true;
    }
  }
  return opts;
}

function listExistingCategories(notesRoot) {
  const byCat = path.join(notesRoot, "archive", "by_category");
  const legacyArchive = path.join(notesRoot, "archive");
  const cats = new Set();
  if (fs.existsSync(byCat)) {
    for (const d of fs.readdirSync(byCat, { withFileTypes: true })) {
      if (d.isDirectory()) cats.add(d.name);
    }
  }
  if (fs.existsSync(legacyArchive)) {
    for (const d of fs.readdirSync(legacyArchive, { withFileTypes: true })) {
      if (d.isDirectory() && d.name !== "by_category" && d.name !== "by_date") {
        cats.add(d.name);
      }
    }
  }
  return Array.from(cats).sort();
}

function collectInboxNotes(inboxDir, filterFiles) {
  if (!fs.existsSync(inboxDir)) return [];
  const allowSet = filterFiles && filterFiles.length > 0 ? new Set(filterFiles) : null;
  const entries = fs
    .readdirSync(inboxDir, { withFileTypes: true })
    .filter((d) => d.isFile() && d.name.toLowerCase().endsWith(".txt"))
    .filter((d) => !allowSet || allowSet.has(d.name))
    .sort((a, b) => a.name.localeCompare(b.name));

  const notes = [];
  for (const entry of entries) {
    const fullPath = path.join(inboxDir, entry.name);
    const content = fs.readFileSync(fullPath, "utf8");
    if (!content.trim()) continue;
    const excerpt =
      content.length <= MAX_NOTE_CHARS
        ? content
        : `${content.slice(0, MAX_NOTE_CHARS - 500)}\n...(中间省略 ${content.length - MAX_NOTE_CHARS} 字)...\n${content.slice(-500)}`;
    notes.push({
      file: entry.name,
      charCount: content.length,
      excerpt,
    });
  }
  return notes;
}

function splitIntoBatches(notes) {
  const batches = [];
  let current = [];
  let currentChars = 0;
  for (const note of notes) {
    const cost = note.excerpt.length + note.file.length + 120;
    if (current.length > 0 && currentChars + cost > MAX_BATCH_PROMPT_CHARS) {
      batches.push(current);
      current = [];
      currentChars = 0;
    }
    current.push(note);
    currentChars += cost;
  }
  if (current.length > 0) batches.push(current);
  return batches;
}

function buildPrompt(batch, existingCategories) {
  const catHint =
    existingCategories.length > 0
      ? `已有归档分类参考（仅作命名一致性参考，完全允许你根据内容自由新建更贴切的新分类）：${existingCategories.join("、")}`
      : "目前尚无历史归档分类，请完全根据各篇内容自由归纳贴切分类。";

  const blocks = batch
    .map(
      (n, idx) =>
        `--- 笔记 ${idx + 1} ---\n文件名: ${n.file}\n字数: ${n.charCount}\n正文:\n${n.excerpt}`
    )
    .join("\n\n");

  return [
    "你是个人笔记整理助手。请对下方每篇临时 .txt 笔记进行内容归纳、分类和短命名，并生成简洁的中文每日总结。",
    "",
    "严格规则：",
    "1. 每一篇笔记都必须出现在 items 数组中，file 字段必须与给定文件名完全一致。",
    "2. category（分类名）：完全由你按内容自由生成，例如“日报”“代码Prompt”“排查记录”“会议纪要”“学习笔记”等，长度严格 <= 8 个字符（不含斜杠或标点）。",
    "3. title（短标题）：概括该篇核心内容，不含日期和扩展名，长度严格 <= 8 个字符（不含 Windows 非法字符）。",
    "4. summary：用一句平实直白的中文短句（<= 50 字）概括核心内容，不要空泛套话。",
    "5. tags：提取 1-3 个便于后续模糊搜索的关键词。",
    "6. daily_summary：用简洁 Markdown 按分类总结本批次要点，若有明确待办事项则单列。",
    `7. ${catHint}`,
    "",
    "只返回符合 JSON Schema 的纯 JSON 对象，不要输出任何额外解释。",
    "",
    blocks,
  ].join("\n");
}

function extractJsonObject(text) {
  const trimmed = String(text || "").trim();
  const fence = trimmed.match(/```(?:json)?\s*([\s\S]*?)```/i);
  const candidate = fence ? fence[1].trim() : trimmed;
  try {
    return JSON.parse(candidate);
  } catch {
    const start = candidate.indexOf("{");
    const end = candidate.lastIndexOf("}");
    if (start !== -1 && end > start) {
      return JSON.parse(candidate.slice(start, end + 1));
    }
    throw new Error(`Unable to parse JSON from model output: ${candidate.slice(0, 300)}`);
  }
}

function callAgy(prompt, opts) {
  const args = [
    "--no-server",
    "--model",
    opts.model,
    "--output-format",
    "json",
    "--disable-slash-commands",
    "--json-schema",
    SCHEMA_PATH,
    "--print-timeout",
    `${Math.max(30, Math.floor(opts.timeoutMs / 1000))}s`,
    "-p",
    prompt,
  ];

  const res = spawnSync(opts.agyPath, args, {
    encoding: "utf8",
    timeout: opts.timeoutMs + 15000,
    maxBuffer: 16 * 1024 * 1024,
    windowsHide: true,
  });

  if (res.error) {
    throw new Error(`Failed to invoke agy CLI (${opts.agyPath}): ${res.error.message}`);
  }
  if (res.status !== 0) {
    const detail = (res.stderr || res.stdout || "").trim().slice(0, 800);
    throw new Error(`agy exited with code ${res.status}: ${detail}`);
  }

  const envelope = extractJsonObject(res.stdout);
  if (envelope.status && envelope.status !== "SUCCESS") {
    throw new Error(`agy status=${envelope.status}: ${JSON.stringify(envelope).slice(0, 500)}`);
  }

  const payload =
    typeof envelope.response === "string"
      ? extractJsonObject(envelope.response)
      : envelope.items
      ? envelope
      : extractJsonObject(JSON.stringify(envelope.response || ""));

  return {
    plan: payload,
    durationSeconds: envelope.duration_seconds || 0,
    usage: envelope.usage || null,
    conversationId: envelope.conversation_id || null,
  };
}

function applyMergedPlan(mergedPlan, opts) {
  const args = [
    APPLY_PLAN_PATH,
    "--notes-root",
    opts.notesRoot,
    "--source",
    opts.source,
    "--model",
    opts.model,
  ];
  if (opts.dryRun) args.push("--dry-run");

  const res = spawnSync(process.execPath, args, {
    input: JSON.stringify(mergedPlan),
    encoding: "utf8",
    maxBuffer: 8 * 1024 * 1024,
    windowsHide: true,
  });

  if (res.error) {
    throw new Error(`Failed to run apply_plan.mjs: ${res.error.message}`);
  }
  if (res.status !== 0) {
    throw new Error(`apply_plan.mjs failed (${res.status}): ${(res.stderr || res.stdout || "").trim()}`);
  }
  return JSON.parse(res.stdout);
}

function main() {
  const opts = parseArgs(process.argv);
  const inboxDir = path.join(opts.notesRoot, "inbox");
  fs.mkdirSync(inboxDir, { recursive: true });
  fs.mkdirSync(path.join(opts.notesRoot, "archive", "by_category"), { recursive: true });
  fs.mkdirSync(path.join(opts.notesRoot, "archive", "by_date"), { recursive: true });

  const notes = collectInboxNotes(inboxDir, opts.files);
  if (notes.length === 0) {
    process.stdout.write(
      `${JSON.stringify(
        {
          ok: true,
          status: "empty_inbox",
          message: "收件箱中没有可归档的非空 .txt 文件，未调用 Antigravity。",
          movedCount: 0,
          skippedCount: 0,
          moved: [],
          skipped: [],
        },
        null,
        2
      )}\n`
    );
    return;
  }

  const existingCategories = listExistingCategories(opts.notesRoot);
  const batches = splitIntoBatches(notes);

  const mergedItems = [];
  const summaries = [];
  let totalDuration = 0;
  let totalTokens = 0;
  const conversationIds = [];

  for (const batch of batches) {
    const prompt = buildPrompt(batch, existingCategories);
    const out = callAgy(prompt, opts);
    if (Array.isArray(out.plan.items)) {
      mergedItems.push(...out.plan.items);
    }
    if (out.plan.daily_summary && String(out.plan.daily_summary).trim()) {
      summaries.push(String(out.plan.daily_summary).trim());
    }
    totalDuration += out.durationSeconds || 0;
    if (out.usage && typeof out.usage.total_tokens === "number") {
      totalTokens += out.usage.total_tokens;
    }
    if (out.conversationId) conversationIds.push(out.conversationId);
  }

  const mergedPlan = {
    items: mergedItems,
    daily_summary: summaries.join("\n\n"),
  };

  const applied = applyMergedPlan(mergedPlan, opts);
  const finalOutput = {
    ...applied,
    status: "archived",
    model: opts.model,
    durationSeconds: Number(totalDuration.toFixed(2)),
    totalTokens,
    conversationIds,
  };
  process.stdout.write(`${JSON.stringify(finalOutput, null, 2)}\n`);
}

try {
  main();
} catch (err) {
  process.stdout.write(
    `${JSON.stringify(
      {
        ok: false,
        status: "error",
        error: err && err.message ? err.message : String(err),
      },
      null,
      2
    )}\n`
  );
  process.exit(1);
}
