<script lang="ts">
  import Diff from "#lib/components/Diff.svelte";
  import Seo from "#lib/components/Seo.svelte";
  import { asDiff, links, sample } from "#lib/sample.js";

  const linked = sample.changes.filter((item) => item.places.length > 0);
  const others = sample.changes.filter((item) => item.places.length === 0);
</script>

<Seo
  title="Example: changes in Bulb & Barrow | Diffodil"
  description="An update of a made-up game, with all changes in its code and data, the affected files of a project and an agent's notes."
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
      {#each links(item) as { label, paths }}
        <p>{label} {#each paths as path, index}{index ? ", " : ""}<span class="yours">{path}</span>{/each}</p>
      {/each}
      <p><strong>Note:</strong> {item.note}</p>
    </div>
  </article>
{/snippet}

<div class="wrap page">
  <h1>Changes in Bulb &amp; Barrow</h1>
  <p class="lead">
    Bulb &amp; Barrow is a made-up game. {sample.session.model} fixed the mods, docs and wiki after the update from build {sample.old} to {sample.new} and wrote a note about each change. You can also read <a href="/session">the whole session</a> or <a href="https://github.com/glockyco/diffodil/tree/main/sample">try the example yourself</a>.
  </p>

  <h2>Mods</h2>
  {#each [...sample.mods].sort((a, b) => b.problems.length - a.problems.length) as mod}
    <article class="sheet mod">
      <p>
        <span class="yours">{mod.mod}</span>
        {mod.problems.length ? "1 problem" : "No problems"}
      </p>
      {#each mod.problems as problem}<p><code>{problem}</code></p>{/each}
      {#if mod.mod === "PriceBoard.dll"}
        <p class="quiet">
          This mod is broken as well, although all names and types are still correct. Since the update, prices are written as 1,450 instead of 1450, and the mod crashes when it tries to read the comma.
        </p>
      {/if}
    </article>
  {/each}

  <h2>Linked to your files ({linked.length})</h2>
  {#each linked as item}{@render entry(item)}{/each}

  <h2>Not linked ({others.length})</h2>
  <p>
    Some files can be out of date without a link. Here it was <span class="yours">docs/seasons.md</span>, because there is a new season.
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
