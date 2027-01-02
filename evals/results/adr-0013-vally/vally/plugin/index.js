import { createRequire } from "node:module";
import { randomUUID } from "node:crypto";
import path from "node:path";
import { computeMetrics } from "__VALLY__/node_modules/@microsoft/vally/dist/trajectory/metrics-collector.js";

const EVALS = process.env.RENTIER_EVALS || "__REPO__/evals";
const require = createRequire(path.join(EVALS, "package.json"));
const { runClaude } = require("./lib/claude.js");
const { parseJsonLines } = require("./lib/trace.js");

function toEvents(stdout, trace) {
  const events = [];
  const names = new Map();
  for (const e of parseJsonLines(stdout)) {
    const agent = e.parent_tool_use_id ? { agentId: e.parent_tool_use_id } : {};
    const blocks = Array.isArray(e.message?.content) ? e.message.content : [];
    if (e.type === "assistant") {
      for (const b of blocks) {
        if (b.type === "text") events.push({ type: "assistant_message", data: { content: b.text }, ...agent });
        if (b.type === "tool_use") {
          names.set(b.id, b.name);
          events.push({ type: "tool_call", data: { toolName: b.name, toolCallId: b.id, arguments: b.input ?? {} }, ...agent });
          if (b.name === "Skill" && b.input?.skill) {
            events.push({ type: "skill_activation", data: { name: b.input.skill, path: "" }, ...agent });
          }
        }
      }
    } else if (e.type === "user") {
      for (const b of blocks.filter((x) => x.type === "tool_result")) {
        events.push({ type: "tool_result", data: { toolName: names.get(b.tool_use_id) ?? "unknown", toolCallId: b.tool_use_id, success: !b.is_error, result: b.content }, ...agent });
      }
    } else if (e.type === "result") {
      for (const [model, u] of Object.entries(e.modelUsage ?? {})) {
        events.push({ type: "token_usage", data: { model, inputTokens: u.inputTokens, outputTokens: u.outputTokens, cacheReadTokens: u.cacheReadInputTokens, cacheWriteTokens: u.cacheCreationInputTokens } });
      }
      events.push({ type: "turn_end", data: { turnId: "0" } });
    }
  }
  for (const i of trace.instructions) events.push({ type: "custom", data: { kind: "instructions_loaded", ...i } });
  return events;
}

class ClaudeCliExecutor {
  name = "claude-cli";
  validateConfig(config) {
    if (config && Object.keys(config).some((k) => k !== "extraAllow")) throw new Error("claude-cli: only extraAllow is supported");
  }
  async execute(stimulus, options) {
    const sessionID = randomUUID();
    const startedAt = new Date();
    const slug = stimulus.name.replace(/[^\w-]/g, "_");
    const run = await runClaude({
      cwd: options.workDir,
      prompt: stimulus.prompt,
      model: options.model,
      timeoutSec: options.timeout / 1000,
      extraAllow: options.executorConfig?.extraAllow ?? [],
      workDir: path.join(process.env.SPIKE_RAW, `${slug}-${sessionID.slice(0, 8)}`),
    });
    if (run.infraError) throw new Error(run.infraError);
    const events = toEvents(run.stdout, run.trace);
    return {
      id: sessionID, stimulus, events,
      metrics: { ...computeMetrics(events), wallTimeMs: run.durationMs, turnCount: run.trace.result.numTurns ?? 0 },
      output: run.trace.finalText, workDir: options.workDir, endReason: "completed",
      metadata: { model: run.trace.model, skillsLoaded: [], startedAt, completedAt: new Date(), executor: this.name, sessionID },
    };
  }
  async shutdown() {}
}

class RuleLoadedGrader {
  metadata = { name: "rule-loaded", description: "Check that a .claude/rules file was loaded", behavior: {}, costProfile: "free", determinism: "static", reference: "reference-free", temporalScope: "trajectory-level" };
  async grade({ trajectory, config }) {
    const loaded = trajectory.events.filter((e) => e.type === "custom" && e.data.kind === "instructions_loaded").map((e) => e.data.file);
    const missing = config.required.filter((r) => !loaded.includes(`.claude/rules/${r}.md`));
    return { name: "rule-loaded", kind: "code", passed: !missing.length, score: missing.length ? 0 : 1, evidence: `loaded: ${loaded.join(", ")}` };
  }
}

export const registerExecutors = (r) => r.register(new ClaudeCliExecutor());
export const registerGraders = (r) => r.register(new RuleLoadedGrader());
