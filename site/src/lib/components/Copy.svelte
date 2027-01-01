<script lang="ts">
  let { text, label }: { text: string; label: string } = $props();
  let copied = $state(false);
  async function copy() {
    await navigator.clipboard.writeText(text);
    copied = true;
    setTimeout(() => (copied = false), 2000);
  }
</script>

<div class="box sheet">
  <!-- A long address breaks after a slash. -->
  <code
    >{#each text.split(/(?<=\/)(?=\w)/) as part}{part}<wbr />{/each}</code
  >
  <button type="button" onclick={copy} aria-label="Copy {label}">{copied ? "Copied" : "Copy"}</button>
  <!-- Beside the button, because its label hides what changes inside of it from screen readers. -->
  <span class="heard" role="status">{copied ? "Copied" : ""}</span>
</div>

<style>
  .heard {
    position: absolute;
    width: 1px;
    height: 1px;
    overflow: hidden;
    clip-path: inset(50%);
  }
  .box {
    position: relative;
    display: flex;
    align-items: stretch;
    justify-content: space-between;
  }
  code {
    padding: 0.8rem 1rem;
    overflow-wrap: break-word;
    min-width: 0;
    line-height: 1.5;
  }
  button {
    flex: none;
    min-width: 5.5rem;
    border: 0;
    border-left: 1px solid var(--line);
    background: var(--ink);
    color: var(--sheet);
    font: 600 0.95rem var(--sans);
    cursor: pointer;
    border-radius: 0 2px 2px 0;
  }
  button:hover {
    background: var(--leaf);
  }
  @media (max-width: 40rem) {
    .box {
      flex-direction: column;
    }
    button {
      min-height: 2.75rem;
      border-radius: 0 0 2px 2px;
    }
  }
</style>
