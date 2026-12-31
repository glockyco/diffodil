<script lang="ts">
  import "../app.css";
  import { page } from "$app/state";
  let { children } = $props();

  const links = [
    { href: "/sample", text: "Sample" },
    { href: "/guide", text: "Guide" },
    { href: "https://github.com/glockyco/diffodil", text: "GitHub" },
  ];

  function switchTheme() {
    const root = document.documentElement;
    const isDark =
      root.dataset.theme === "dark" ||
      (!root.dataset.theme && matchMedia("(prefers-color-scheme: dark)").matches);
    root.dataset.theme = isDark ? "light" : "dark";
    try {
      localStorage.setItem("diffodil-theme", root.dataset.theme);
    } catch {
      // The choice then lasts until the page is left.
    }
  }
</script>

<a class="skip" href="#main">Skip to content</a>
<header class="wrap">
  <a class="name" href="/"><img src="/favicon.svg" alt="" width="34" height="34" />Diffodil</a>
  <nav aria-label="Main">
    {#each links as { href, text }}
      <a {href} aria-current={page.url.pathname === href ? "page" : undefined}>{text}</a>
    {/each}
    <button type="button" onclick={switchTheme} aria-label="Switch between light and dark">
      <svg viewBox="0 0 20 20" width="20" height="20" aria-hidden="true">
        <circle cx="10" cy="10" r="7.5" fill="none" stroke="currentColor" stroke-width="1.6" />
        <path d="M10 2.5a7.5 7.5 0 0 1 0 15z" fill="currentColor" />
      </svg>
    </button>
  </nav>
</header>
<main id="main">{@render children()}</main>
<footer class="wrap quiet">
  <p>
    Diffodil is free and open source under the MIT license. Made by
    <a href="https://glockyco.com">glockyco</a>.
  </p>
  <p>Are you an agent? Read <a href="/llms.txt">/llms.txt</a>.</p>
</footer>

<style>
  .skip {
    position: absolute;
    left: -999px;
  }
  .skip:focus {
    left: 1rem;
    top: 1rem;
  }
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.25rem 1.5rem;
    padding-block: 1.1rem;
  }
  .name {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    font: 600 1.35rem var(--serif);
    text-decoration: none;
  }
  nav {
    display: flex;
    align-items: center;
    gap: clamp(0.9rem, 3vw, 1.6rem);
  }
  nav a {
    padding-block: 0.4rem;
    text-decoration-color: transparent;
  }
  nav a:hover,
  nav a[aria-current] {
    text-decoration-color: var(--leaf);
  }
  button {
    display: grid;
    place-items: center;
    width: 2.5rem;
    height: 2.5rem;
    margin-right: -0.6rem;
    border: 0;
    background: none;
    color: inherit;
    cursor: pointer;
  }
  footer {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    gap: 0.5rem 2rem;
    margin-top: 5rem;
    padding-block: 1.5rem 2.5rem;
    border-top: 1px solid var(--line);
    font-size: 0.95rem;
  }
</style>
