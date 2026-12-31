<script lang="ts">
  import Diff from "./Diff.svelte";
  import { asDiff, change, files, fix } from "#lib/sample.js";

  let { name, path, line }: { name: string; path: string; line: string } = $props();
  const item = $derived(change(name));
  // The text below the records says why this page needed nothing.
  const own = $derived(files(item).filter((file) => file.path !== "docs/stall.md"));
</script>

<article class="sheet">
  <section>
    <h3>Change in the game</h3>
    <p class="quiet"><code>{item.title ?? item.name}</code></p>
    <Diff text={asDiff(item)} label="What the game changed" />
  </section>
  <section>
    <h3>Linked files</h3>
    <ul>
      {#each own as file}
        <li><span class="yours">{file.path}</span> {file.how}</li>
      {/each}
    </ul>
    <p>{#each line.split("`") as part, index}{#if index % 2}<code>{part}</code>{:else}{part}{/if}{/each}</p>
  </section>
  <section>
    <h3>The fix</h3>
    <p><span class="yours">{path}</span></p>
    <Diff text={fix(path).diff} label="What the agent changed" />
  </section>
</article>

<style>
  article {
    display: grid;
    grid-template-columns: minmax(0, 5fr) minmax(0, 4fr) minmax(0, 6fr);
  }
  section {
    display: flex;
    flex-direction: column;
    gap: 0.6rem;
    padding: 1.1rem 1.1rem 1.25rem;
    min-width: 0;
  }
  section + section {
    border-left: 1px solid var(--line);
  }
  h3 {
    font-size: 1.05rem;
  }
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
    display: grid;
    gap: 0.4rem;
  }
  @media (max-width: 56rem) {
    article {
      grid-template-columns: minmax(0, 1fr);
    }
    section + section {
      border-left: 0;
      border-top: 1px solid var(--line);
    }
  }
</style>
