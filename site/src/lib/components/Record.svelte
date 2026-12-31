<script lang="ts">
  import type { Snippet } from "svelte";
  import Diff from "./Diff.svelte";
  import { asDiff, change, fix } from "#lib/sample.js";

  let { name, path, title, children }: { name: string; path: string; title: string; children: Snippet } =
    $props();
  const item = $derived(change(name));
</script>

<article class="sheet">
  <header>
    <h3>{title}</h3>
    <p>{@render children()}</p>
  </header>
  <section>
    <p class="quiet">In the game: <code>{item.title ?? item.name}</code></p>
    <Diff text={asDiff(item)} label="Change in the game" />
  </section>
  <section>
    <p class="quiet">Fixed by the agent: <code>{path}</code></p>
    <Diff text={fix(path).diff} label="Change by the agent" />
  </section>
</article>

<style>
  article {
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  }
  header {
    grid-column: 1 / -1;
    padding: 1.1rem 1.1rem 1rem;
    border-bottom: 1px solid var(--line);
  }
  h3 {
    font-size: 1.15rem;
    margin-bottom: 0.3rem;
  }
  section {
    display: flex;
    flex-direction: column;
    gap: 0.6rem;
    padding: 0.9rem 1.1rem 1.25rem;
    min-width: 0;
  }
  section + section {
    border-left: 1px solid var(--line);
  }
  @media (max-width: 52rem) {
    article {
      grid-template-columns: minmax(0, 1fr);
    }
    section + section {
      border-left: 0;
      border-top: 1px solid var(--line);
    }
  }
</style>
