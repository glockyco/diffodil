import data from "./sample.json";

export interface Place {
  kind: string;
  source: string;
  where: string;
}
export interface Change {
  area: "code" | "data";
  name: string;
  what: string;
  title?: string;
  text: string;
  places: Place[];
  note?: string;
}

export const sample = data as unknown as Omit<typeof data, "changes"> & { changes: Change[] };

/** How long the session took, in words. */
export const duration = `about ${Math.round(sample.session.seconds / 60)} minutes`;

export const change = (name: string) => sample.changes.find((item) => item.name === name)!;
export const fix = (path: string) => sample.files.find((item) => item.path === path)!;

const how: Record<string, string> = {
  patches: "Patched in",
  calls: "Called in",
  reads: "Read in",
  writes: "Written in",
  mention: "Mentioned in",
  mayName: "Maybe mentioned in",
};

/** The project's files for a change, grouped by how they use it. */
export function links(item: Change) {
  const found = new Map<string, Set<string>>();
  for (const { kind, source } of item.places) {
    const label = how[kind] ?? "Used in";
    found.set(label, (found.get(label) ?? new Set()).add(source));
  }
  return [...found].map(([label, paths]) => ({ label, paths: [...paths] }));
}

/** The text of a change as a diff. Data has old and new values instead of lines. */
export function asDiff(item: Change) {
  if (item.area === "code") return item.text;
  return item.text
    .split("\n")
    .flatMap((line) => {
      const match = /^(.*?): (.*), now (.*)$/.exec(line);
      if (match) return [`-${match[1]}: ${match[2]}`, `+${match[1]}: ${match[3]}`];
      return [`${item.what === "removed" ? "-" : item.what.startsWith("new") ? "+" : " "}${line}`];
    })
    .join("\n")
    .replaceAll("`", "");
}
