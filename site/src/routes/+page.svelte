<script lang="ts">
  import Copy from "#lib/components/Copy.svelte";
  import Flower from "#lib/components/Flower.svelte";
  import Record from "#lib/components/Record.svelte";
  import Seo from "#lib/components/Seo.svelte";
  import { duration, sample } from "#lib/sample.js";

  const setup =
    "Read https://diffodil.glockyco.com/get-started.md and set up Diffodil in this repository.";
</script>

<Seo
  title="Diffodil: fix your mods and wiki after a game update"
  description="A command-line tool for people who make wikis, maps or mods for Unity games. After an update, you can see what changed and which of your files need another look."
  path="/"
/>

<div class="hero wrap">
  <div class="words">
    <h1>Fix your mods and wiki after a game update</h1>
    <p class="lead">
      Diffodil is a command-line tool for people who make wikis, maps or mods for Unity games.
      After an update, your coding agent can use it to find out what changed in the game and which of
      your files need another look.
    </p>
    <div class="setup">
      <p><strong>To get started, paste this into your coding agent:</strong></p>
      <Copy text={setup} label="the prompt" />
      <p class="quiet">
        Do this before the next update, because you need a copy of the old version to compare with. You
        can also <a href="#install">install it yourself</a>.
      </p>
    </div>
  </div>
  <div class="flower"><Flower /></div>
</div>

<section class="wrap demo">
  <h2>Example</h2>
  <p class="lead">
    Bulb &amp; Barrow is a made-up game about selling flower bulbs, with two mods, a few docs and a wiki.
    After an update of the game, {sample.session.model} got this prompt:
  </p>
  <blockquote class="sheet">{sample.session.prompt.replaceAll("`", "")}</blockquote>
  <p>
    It fixed all seven outdated files in {duration}. Three of them are below. There is also a list of <a href="/sample">all {sample.changes.length} changes in the game</a> and a recording of <a href="/session">the whole session</a>.
  </p>
  <Record name="Stall.Sell" path="mods/SalesLog/SalesLog.cs" title="A broken patch in a mod">
    The parameter <code>count</code> was renamed to <code>amount</code>, and Harmony patches only work
    with the right name.
  </Record>
  <Record name="Garden.Water" path="docs/watering.md" title="Outdated advice in the docs">
    Players used to water their bulbs three times a day. Since the update, a bulb only grows from the first watering each day.
  </Record>
  <Record name="bulbs/king_alfred" path="wiki/King Alfred.md" title="An old price in the wiki">
    King Alfred bulbs now sell for 1450 instead of 1200.
  </Record>
  <p>GPT-6.3 Astra and Claude Sonnet 5.6 fixed the same seven files.</p>
</section>

<section class="wrap how">
  <h2>How to use it</h2>
  <ol>
    <li>
      <h3>Before an update</h3>
      <p>
        Set up Diffodil in your project with the prompt above, or run <code>diffodil init</code>
        yourself. You only have to do this once.
      </p>
    </li>
    <li>
      <h3>After an update</h3>
      <p>
        Ask your agent to run <code>diffodil check</code> and fix what's out of date. If you export data
        from the game, make a new export first.
      </p>
    </li>
    <li>
      <h3>When the agent is done</h3>
      <p>
        Open <code>diffodil.done.json</code> to read what it did about each change, and why it left some
        files alone.
      </p>
    </li>
  </ol>
</section>

<section class="wrap limits">
  <h2>Supported games</h2>
  <p>
    Diffodil works with Unity games that you installed through Steam, on Windows, macOS and Linux. Mono games work best. If there is a <code>GameAssembly.dll</code> in the game's folder, it's an IL2CPP game.
  </p>
  <h3>Mono</h3>
  <p>You see a C# diff of every change, and which patches and calls in your mods are broken.</p>
  <h3>IL2CPP</h3>
  <p>
    There is only a list of methods that may have changed, without C#. Expect false alarms. In tests with three updates of one game, about half of the methods hadn't really changed. To check your mods, start the updated game once with MelonLoader or BepInEx first. Only the Windows versions of these games can be compared.
  </p>
  <h3>Data</h3>
  <p>
    If you export the game's data to SQLite or JSON files, you can compare those too. This also works for games without Unity.
  </p>
  <p><a href="/guide#limits">All limits</a></p>
</section>

<section class="wrap why">
  <h2>Background</h2>
  <p>
    Diffodil was made for the wikis, maps and mods on <a href="https://compendiums.org/">compendiums.org</a>. Coding agents do most of the work on them, and the games are updated a lot.
  </p>
  <p>
    After every update, the agents had to find out which pages and mods were out of date, and some things were missed. After one update of Ancient Kingdoms, for example, a rule was corrected on the website, but the old one was still in a mod almost two months later.
  </p>
</section>

<section class="wrap install" id="install">
  <h2>Install it yourself</h2>
  <div class="ways">
    <div>
      <h3>macOS (Apple silicon) and Linux (x64)</h3>
      <Copy text="curl -fsSL https://diffodil.glockyco.com/install.sh | sh" label="the command for macOS and Linux" />
    </div>
    <div>
      <h3>Windows (x64), in PowerShell</h3>
      <Copy text="irm https://diffodil.glockyco.com/install.ps1 | iex" label="the command for Windows" />
    </div>
    <div>
      <h3>Other systems, with the .NET 10 SDK</h3>
      <Copy text="dotnet tool install --global Diffodil" label="the command for .NET" />
    </div>
  </div>
  <p>
    You don't need administrator rights. After the installation, run <code>diffodil init</code> in your project's folder. If you have mods, build them first. Don't publish the new <code>.diffodil</code> folder, because there is code from the game in it.
  </p>
  <p>
    To update Diffodil, run the same command again. If something doesn't work, you can <a href="https://github.com/glockyco/diffodil/issues">open an issue</a>.
  </p>
</section>

<style>
  .hero {
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 19rem);
    gap: clamp(2rem, 6vw, 5rem);
    align-items: center;
    padding-block: clamp(1.5rem, 5vw, 3.5rem) clamp(3rem, 7vw, 5rem);
  }
  .words {
    display: grid;
    gap: 1.4rem;
  }
  .lead {
    font-size: 1.2rem;
    line-height: 1.55;
    max-width: 44rem;
  }
  .setup {
    display: grid;
    gap: 0.6rem;
    margin-top: 0.6rem;
  }
  .flower {
    border-bottom: 1px solid var(--ink);
  }
  .demo,
  .limits,
  .why,
  .install {
    display: grid;
    gap: 1.25rem;
    margin-top: clamp(3rem, 7vw, 5.5rem);
  }
  .demo {
    margin-top: 0;
  }
  .demo > p:not(.lead) {
    max-width: 48rem;
  }
  .how {
    margin-top: clamp(3rem, 7vw, 5.5rem);
  }
  ol {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(15rem, 1fr));
    gap: 1.75rem 2rem;
    margin: 1.5rem 0 0;
    padding: 0;
    list-style: none;
    counter-reset: step;
  }
  li {
    counter-increment: step;
    border-top: 2px solid var(--ink);
    padding-top: 0.8rem;
  }
  li h3::before {
    content: counter(step) ". ";
  }
  li p {
    margin-top: 0.4rem;
  }
  blockquote {
    margin: 0;
    padding: 0.9rem 1.1rem;
    max-width: 48rem;
    font: 1.15rem/1.5 var(--serif);
  }
  .limits {
    gap: 0.6rem;
  }
  .limits h3 {
    margin-top: 0.8rem;
  }
  .limits > p,
  .why > p,
  .install > p {
    max-width: 48rem;
  }
  .ways {
    display: grid;
    gap: 1.25rem;
    max-width: 48rem;
  }
  .ways > div {
    display: grid;
    gap: 0.5rem;
  }
  @media (max-width: 52rem) {
    .hero {
      grid-template-columns: minmax(0, 1fr);
    }
    .flower {
      width: min(14rem, 65%);
      margin-inline: auto;
    }
  }
</style>
