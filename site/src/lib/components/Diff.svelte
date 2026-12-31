<script lang="ts">
  let { text, label }: { text: string; label: string } = $props();
  const lines = $derived(
    text
      .replaceAll("\t", "  ")
      // A gap says something only between two parts.
      .replace(/^@@\n(\s*\n)*|\n@@$/g, "")
      .split("\n"),
  );
  const kind = (line: string) =>
    line.startsWith("+") ? "added" : line.startsWith("-") ? "removed" : line === "@@" ? "gap" : "";
</script>

<pre role="group" aria-label={label}>{#each lines as line}<span class={kind(line)}
      >{line === "@@" ? "···" : line || " "}
</span>{/each}</pre>

<style>
  pre {
    font-size: 0.82rem;
    padding-block: 0.35rem;
  }
  span {
    display: block;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
    /* A line that wraps goes on below its text, not below its sign. */
    padding-inline: calc(0.75rem + 2ch) 0.75rem;
    text-indent: -2ch;
  }
  .added {
    background: var(--leaf-wash);
    color: var(--leaf);
  }
  .removed {
    background: var(--brick-wash);
    color: var(--brick);
  }
  .gap {
    color: var(--quiet);
  }
</style>
