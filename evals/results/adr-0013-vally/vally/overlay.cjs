// Runs as an environment.commands step: overlay CLAUDE.md and .claude from the live tree onto the fixture.
const fs = require("node:fs"), path = require("node:path"), { execFileSync } = require("node:child_process");
const EVALS = process.env.RENTIER_EVALS || "__REPO__/evals";
const { worktreeSnapshot, filesUnder } = require(EVALS + "/lib/snapshot.js");
const { assetPath } = require(EVALS + "/lib/assets.js"), { resolveExecutable } = require(EVALS + "/lib/exec.js");
const cwd = process.cwd(), args = process.argv.slice(2), orphan = args.includes("--orphan");
const inputs = worktreeSnapshot(path.dirname(EVALS));
for (const p of ["CLAUDE.md", ".claude"]) {
  fs.rmSync(path.join(cwd, p), { recursive: true, force: true });
  for (const rel of filesUnder(inputs, p)) {
    fs.mkdirSync(path.dirname(path.join(cwd, rel)), { recursive: true });
    fs.writeFileSync(path.join(cwd, rel), inputs.read(rel));
  }
}
for (const a of args.filter((x) => x.includes(":"))) fs.rmSync(path.join(cwd, assetPath(inputs, a)), { recursive: true, force: true });
const git = (...a) => execFileSync(resolveExecutable("git"), ["-c", "user.name=evals", "-c", "user.email=evals@localhost", ...a], { cwd, stdio: "pipe" });
if (orphan) { fs.rmSync(path.join(cwd, ".git"), { recursive: true, force: true }); git("init", "-q"); }
git("add", "-A"); git("commit", "-q", "--no-verify", "--allow-empty", "-m", "evals: overlay");
