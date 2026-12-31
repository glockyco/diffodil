// Turns a recorded agent session on the sample into src/lib/sample.json.
//
//   bun run record <folder>
//
// The folder holds result.json (.diffodil/last.json of the first check), done.json (diffodil.done.json that the agent
// wrote), changes.diff (git diff of its work), events.jsonl (omp --mode json) and session.json (agent, model, date,
// version, seconds).
import { join, resolve } from "node:path";

const folder = resolve(process.argv[2] ?? "");
const read = (name: string) => Bun.file(join(folder, name)).text();
const LONGEST_OUTPUT = 1500;

type Change = { name: string; note?: string; places: unknown[] };
type Block = { type: string; text?: string };

const result = JSON.parse(await read("result.json"));
const done = JSON.parse(await read("done.json"));
const notes = new Map<string, string>(
  done.changes.map((item: { name: string; note: string }) => [item.name, item.note]),
);

/** The diff of each file as { path, lines }, without the binary files. */
const files = (await read("changes.diff"))
  .split(/^diff --git /m)
  .slice(1)
  .filter((part) => part.includes("\n@@"))
  .map((part) => ({
    path: /\+\+\+ b\/(.*?)\t?\n/.exec(part)![1],
    diff: part
      .slice(part.indexOf("\n@@") + 1)
      .replace(/^@@.*$/gm, "@@")
      .trimEnd(),
  }));

const steps: { tool: string; input: string; output: string }[] = [];
const texts: string[] = [];
const calls = new Map<string, number>();
for (const line of (await read("events.jsonl")).trim().split("\n")) {
  const event = JSON.parse(line);
  if (event.type === "tool_execution_start") {
    calls.set(event.toolCallId, steps.length);
    const input = event.args.command ?? event.args.input ?? event.args.path;
    steps.push({ tool: event.toolName, input: clean(input), output: "" });
  }
  if (event.type !== "message_end") continue;
  // A message can also be a plain string.
  const content: Block[] =
    typeof event.message.content === "string"
      ? [{ type: "text", text: event.message.content }]
      : event.message.content;
  const text = content
    .filter((block) => block.type === "text")
    .map((block) => block.text)
    .join("\n");
  if (event.message.role === "assistant" && text) texts.push(text);
  if (event.message.role === "toolResult") {
    const step = steps[calls.get(event.message.toolCallId)!];
    const output = clean(text);
    step.output =
      output.length > LONGEST_OUTPUT
        ? `${output.slice(0, LONGEST_OUTPUT)}\n[${(output.length - LONGEST_OUTPUT).toLocaleString("en")} more characters]`
        : output;
  }
}

/** Leaves out where this computer keeps its files. */
function clean(text: string) {
  return text
    .replaceAll(/\/(private\/)?tmp\/diffodil-demo/g, "/sample")
    .replaceAll(/\/Users\/[^/\s"]+/g, "~")
    .replaceAll(/\/nix\/store\/[a-z0-9]{32}-/g, "/nix/store/");
}

await Bun.write(
  new URL("../src/lib/sample.json", import.meta.url),
  JSON.stringify(
    {
      session: JSON.parse(await read("session.json")),
      game: result.game,
      old: result.old,
      new: result.new,
      changes: result.changes.map((change: Change) => ({ ...change, note: notes.get(change.name) })),
      mods: result.mods,
      files,
      steps,
      answer: clean(texts.at(-1)!),
    },
    null,
    2,
  ) + "\n",
);
