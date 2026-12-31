<script lang="ts">
  import Diff from "#lib/components/Diff.svelte";
  import Seo from "#lib/components/Seo.svelte";
  import { asDiff, files, sample } from "#lib/sample.js";

  const linked = sample.changes.filter((item) => item.places.length > 0);
  const others = sample.changes.filter((item) => item.places.length === 0);
</script>

<Seo
  title="Example: an update of Bulb & Barrow | Diffodil"
  description="All changes that Diffodil found in an update of an invented game, with the files that are linked to each one and the agent's notes."
  path="/sample"
/>

{#snippet entry(item: (typeof sample.changes)[number])}
  <article class="sheet">
    <header>
      <h3><code>{item.name}</code></h3>
      <p class="quiet">{item.title ? `${item.title}, ` : ""}{item.what}</p>
    </header>
    <Diff text={asDiff(item)} label="What changed in {item.name}" />
    <div class="notes">
      {#each files(item) as file}
        <p><span class="yours">{file.path}</span> {file.how}</p>
      {/each}
      <p><strong>The agent's note:</strong> {item.note}</p>
    </div>
  </article>
{/snippet}

<div class="wrap page">
  <h1>An update of {sample.game}</h1>
  <p class="lead">
    These are all changes that Diffodil found between build {sample.old} and build {sample.new} of the
    invented game, the files that are linked to them, and what the agent noted for each.
  </p>
  <p>
    <a href="/session">Read the agent's session</a>, or
    <a href="https://github.com/glockyco/diffodil/tree/main/sample">try the example yourself</a>.
  </p>

  <h2>Mods</h2>
  {#each sample.mods as mod}
    <article class="sheet mod">
      <p>
        <span class="yours">{mod.mod}</span>
        {mod.problems.length ? "no longer matches the game" : "still matches the game"}
      </p>
      {#each mod.problems as problem}<p><code>{problem}</code></p>{/each}
      {#if mod.mod === "PriceBoard.dll"}
        <p class="quiet">
          Every method that it uses still exists. It breaks anyway, because the game now writes prices
          as 1,450 and the mod can't read the comma. See <code>Stall.Refresh</code> below.
        </p>
      {/if}
    </article>
  {/each}

  <h2>Linked to the project's files ({linked.length})</h2>
  {#each linked as item}{@render entry(item)}{/each}

  <h2>Not linked ({others.length})</h2>
  <p>
    None of the project's files mention these by name. The agent read them too and noticed that
    <span class="yours">docs/seasons.md</span> was missing the new fourth season.
  </p>
  {#each others as item}{@render entry(item)}{/each}
</div>

<style>
  .page {
    max-width: 52rem;
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 1.1rem;
    padding-top: 2rem;
  }
  h1 {
    font-size: clamp(1.9rem, 4.5vw, 2.8rem);
  }
  .lead {
    font-size: 1.15rem;
  }
  h2 {
    margin-top: 2.2rem;
  }
  article header,
  .notes,
  .mod {
    display: grid;
    gap: 0.35rem;
    padding: 0.9rem 1rem;
  }
  article header {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    gap: 0.2rem 0.9rem;
    border-bottom: 1px solid var(--line);
  }
  h3 {
    font: 600 1rem var(--mono);
    overflow-wrap: anywhere;
  }
  h3 code {
    font-size: 1em;
  }
  .notes {
    border-top: 1px solid var(--line);
  }
  .mod code {
    overflow-wrap: anywhere;
  }
</style>
