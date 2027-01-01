<script lang="ts">
  import { marked } from "marked";
  import guide from "../../../../src/Diffodil/guide.md?raw";
  import Seo from "#lib/components/Seo.svelte";

  const id = (text: string) => text.toLowerCase().replaceAll(/[^a-z0-9]+/g, "-");
  const headings = [...guide.matchAll(/^## (.*)$/gm)].map((match) => match[1]);
  const html = (marked.parse(guide) as string)
    .replaceAll(/<h2>(.*?)<\/h2>/g, (_, text) => `<h2 id="${id(text)}">${text}</h2>`)
    // Somebody without a mouse can scroll these too.
    .replaceAll("<table>", '<div class="scroll" role="region" aria-label="Table" tabindex="0"><table>')
    .replaceAll("<pre>", '<pre role="region" aria-label="Example file" tabindex="0">')
    .replaceAll("</table>", "</table></div>");
</script>

<Seo
  title="Guide | Diffodil"
  description="How to work through a game update with Diffodil, with all commands, settings and limits."
  path="/guide"
/>

<div class="wrap page">
  <nav aria-label="On this page">
    {#each headings as heading}<a href="#{id(heading)}">{heading}</a>{/each}
  </nav>
  <article>{@html html}</article>
</div>

<style>
  .page {
    display: grid;
    grid-template-columns: 11rem minmax(0, 46rem);
    gap: 3rem;
    padding-top: 2rem;
  }
  nav {
    position: sticky;
    top: 2rem;
    align-self: start;
    display: grid;
    gap: 0.5rem;
  }
  nav a {
    text-decoration: none;
  }
  article :global(h1) {
    font-size: clamp(1.9rem, 4.5vw, 2.8rem);
  }
  article :global(h2) {
    margin-top: 2.6rem;
    scroll-margin-top: 1rem;
  }
  article :global(p),
  article :global(ul),
  article :global(ol) {
    margin-block: 0.9rem;
  }
  article :global(li) {
    margin-block: 0.35rem;
  }
  article :global(pre) {
    background: var(--sheet);
    border: 1px solid var(--line);
    border-radius: 3px;
    padding: 1rem;
    font-size: 0.82rem;
  }
  article :global(.scroll) {
    margin-block: 1rem;
    overflow-x: auto;
    background: var(--sheet);
    border: 1px solid var(--line);
    border-radius: 3px;
  }
  article :global(table) {
    border-collapse: collapse;
    min-width: 34rem;
    width: 100%;
  }
  article :global(th),
  article :global(td) {
    text-align: left;
    vertical-align: top;
    padding: 0.6rem 0.9rem;
  }
  article :global(tbody tr) {
    border-top: 1px solid var(--line);
  }
  article :global(td:first-child code) {
    white-space: nowrap;
  }
  @media (max-width: 56rem) {
    .page {
      grid-template-columns: minmax(0, 1fr);
      gap: 1.5rem;
    }
    nav {
      position: static;
      display: flex;
      flex-wrap: wrap;
      gap: 0.4rem 1.2rem;
    }
  }
</style>
