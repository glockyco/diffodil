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

export const change = (name: string) => sample.changes.find((item) => item.name === name)!;
export const fix = (path: string) => sample.files.find((item) => item.path === path)!;

const verbs: Record<string, string> = {
  patches: "patches it",
  calls: "calls it",
  reads: "reads it",
  writes: "writes it",
  mention: "names it",
  mayName: "may name it",
  oldValue: "may hold the old value",
  sharesField: "uses the same field",
};

/** The files that depend on a change, each once, with how. */
export function files(item: Change) {
  const found = new Map<string, Set<string>>();
  for (const place of item.places) {
    if (!found.has(place.source)) found.set(place.source, new Set());
    found.get(place.source)!.add(verbs[place.kind] ?? "depends on it");
  }
  return [...found].map(([path, how]) => ({ path, how: [...how].join(", ") }));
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
