<script lang="ts">
  import { marked } from "marked";
  import Seo from "#lib/components/Seo.svelte";
  import { sample } from "#lib/sample.js";
  const { session, steps, answer } = sample;
  const date = new Date(session.date).toLocaleDateString("en-GB", { dateStyle: "long" });
</script>

<Seo
  title="A recorded session | Diffodil"
  description="How a coding agent handled an update of an invented game with Diffodil: its prompt, every command it ran and its answer."
  path="/session"
/>

<div class="wrap page">
  <h1>A recorded session</h1>
  <p class="lead">
    {session.model} in {session.agent}, {date}, Diffodil {session.version}, {session.seconds} seconds.
    These are all {steps.length} steps. Long output is cut, and paths of the test computer are
    shortened.
  </p>
  <h2>The prompt</h2>
  <blockquote class="sheet">{session.prompt.replaceAll("`", "")}</blockquote>
  <h2>What the agent did</h2>
  <ol>
    {#each steps as step, index}
      <li>
        <details class="sheet" open={index === 0}>
          <summary><code>{step.input.trim().split("\n")[0].slice(0, 140)}</code></summary>
          <!-- svelte-ignore a11y_no_noninteractive_tabindex -->
          <pre tabindex="0" role="region" aria-label="Step {index + 1}"><b>{step.input.trim()}</b>

{step.output}</pre>
        </details>
      </li>
    {/each}
  </ol>
  <h2>Its answer</h2>
  <!-- The text is a recording in this repository. -->
  <div class="sheet answer">{@html marked.parse(answer)}</div>
</div>

<style>
  .page {
    max-width: 52rem;
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 1.1rem;
    padding-top: 2rem;
  }
  .lead {
    font-size: 1.15rem;
  }
  h1 {
    font-size: clamp(1.9rem, 4.5vw, 2.8rem);
  }
  h2 {
    margin-top: 1.8rem;
  }
  blockquote {
    margin: 0;
    padding: 1rem 1.2rem;
    font: 1.15rem/1.5 var(--serif);
  }
  ol {
    margin: 0;
    padding: 0;
    list-style: none;
    display: grid;
    gap: 0.6rem;
  }
  summary {
    padding: 0.7rem 1rem;
    cursor: pointer;
    overflow-wrap: anywhere;
  }
  pre {
    border-top: 1px solid var(--line);
    padding: 0.9rem 1rem;
    max-height: 30rem;
    overflow: auto;
    font-size: 0.82rem;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
  .answer {
    padding: 0.4rem 1.3rem 1rem;
  }
  .answer :global(p),
  .answer :global(ul) {
    margin-block: 0.8rem;
  }
</style>
