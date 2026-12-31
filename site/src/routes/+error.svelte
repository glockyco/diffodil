<script lang="ts">
  import { page } from "$app/state";
</script>

<svelte:head><title>Not found: Diffodil</title></svelte:head>

<section class="wrap">
  <h1>{page.status === 404 ? "There is no page here" : "This page did not load"}</h1>
  <p>
    <a href="/">Diffodil's start page</a> and the <a href="/guide">guide</a> lead to everything else.
  </p>
</section>

<style>
  h1 {
    margin-block: 4rem 0.75rem;
  }
</style>
