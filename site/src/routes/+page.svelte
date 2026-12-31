<script lang="ts">
  import Copy from "#lib/components/Copy.svelte";
  import Flower from "#lib/components/Flower.svelte";
  import Record from "#lib/components/Record.svelte";
  import Seo from "#lib/components/Seo.svelte";
  import { sample } from "#lib/sample.js";

  const setup =
    "Read https://diffodil.glockyco.com/get-started.md and set up Diffodil in this repository.";
</script>

<Seo
  title="Diffodil: find out what a game update broke in your mods and wiki"
  description="A command-line tool for coding agents. After an update of a Unity game, it lists what changed and which of your mods, docs and wiki pages that affects."
  path="/"
/>

<div class="hero wrap">
  <div class="words">
    <h1>Find out what a game update broke in your mods and wiki</h1>
    <p class="lead">
      Diffodil is a command-line tool for coding agents. After an update of a Unity game, it compares the new version with the old one and lists what changed and which of your mods, docs and wiki pages depend on it. Your agent can then fix what is out of date.
    </p>
    <div class="setup">
      <p><strong>To set it up, open your project in your coding agent and paste this:</strong></p>
      <Copy text={setup} label="the prompt" />
      <p class="quiet">
        Do this before the next update. Steam deletes the old version of the game, and Diffodil needs a
        copy of it to compare with. You can also <a href="#install">install it yourself</a>.
      </p>
    </div>
  </div>
  <div class="flower"><Flower /></div>
</div>

<section class="wrap demo">
  <h2>Example: an update of Bulb &amp; Barrow</h2>
  <p class="lead">
    Bulb &amp; Barrow is a small game invented for this example. Its project has two mods, docs and a
    wiki. After an update of the game, {sample.session.model} got this prompt: "{sample.session.prompt.replaceAll("`", "")}"
    It fixed all seven outdated files in {sample.session.seconds} seconds. These are three of them.
  </p>
  <Record
    name="Stall.Sell"
    path="mods/SalesLog/SalesLog.cs"
    line="The mod's patch asks for the parameter `count`, which is now called `amount`."
  />
  <Record
    name="Garden.Water"
    path="docs/watering.md"
    line="The page says that watering three times a day helps. Now only the first time counts."
  />
  <Record name="bulbs/king_alfred" path="wiki/King Alfred.md" line="The table in the wiki shows the old price." />
  <p>
    The page <span class="yours">docs/stall.md</span> also names a method that changed. The agent left
    it as it was, because the text is still correct. GPT-6.3 Astra and Claude Sonnet 5.6 fixed the same seven files
    in our tests.
  </p>
  <p class="more">
    <a href="/sample">See all {sample.changes.length} changes</a>
    <a href="/session">Read the agent's session</a>
  </p>
</section>

<section class="wrap how">
  <h2>How to use it</h2>
  <ol>
    <li>
      <h3>Before an update</h3>
      <p>
        Run <code>diffodil init</code> once, or let your agent do it. It writes the settings
        file <code>diffodil.toml</code> and saves a copy of the game's code.
      </p>
    </li>
    <li>
      <h3>After an update</h3>
      <p>
        Tell your agent that the game was updated, and to run <code>diffodil check</code> and fix what
        it affects.
      </p>
    </li>
    <li>
      <h3>While the agent works</h3>
      <p>
        It gets a list with broken mods first, then changes that are linked to your files, then all others.
        For each change it can read the old and new code.
      </p>
    </li>
    <li>
      <h3>When it is done</h3>
      <p>
        Read <code>diffodil.done.json</code>. It says for each change what the agent did, or why
        nothing had to be done.
      </p>
    </li>
  </ol>
</section>

<section class="wrap limits">
  <h2>Supported games</h2>
  <p>
    Diffodil works with Unity games that you installed through Steam. Developers build Unity games in one of two ways, Mono or IL2CPP, and Diffodil can show more for Mono. If the game's folder contains <code>GameAssembly.dll</code>, the game uses IL2CPP. Otherwise it uses Mono.
  </p>
  <div class="scroll sheet">
    <table>
      <thead>
        <tr><th scope="col">Game</th><th scope="col">Changes in the code</th><th scope="col">Your mods</th></tr>
      </thead>
      <tbody>
        <tr>
          <th scope="row">Mono</th>
          <td data-label="Changes in the code">Every change, with the old and new C#</td>
          <td data-label="Your mods">Finds patches and calls that no longer match the game</td>
        </tr>
        <tr>
          <th scope="row">IL2CPP</th>
          <td data-label="Changes in the code">
            A list of methods that may have changed, without C#. In tests with one game, about half of
            the listed methods had changed. If the game's metadata version is above 106, only your mods can
            be checked.
          </td>
          <td data-label="Your mods">
            Finds the same, once you have started the updated game with its mod loader, such as MelonLoader
            or BepInEx
          </td>
        </tr>
      </tbody>
    </table>
  </div>
  <p>
    If your project exports data from the game into SQLite or JSON files, Diffodil compares that data
    too. For Mono games, it also lists new fields that your export may be missing. It can't see
    changes that the developers make only on their servers.
    <a href="/guide#limits">Read about all limits</a>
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
    The scripts install Diffodil for your user account only and need no administrator rights. After that, build your mods and run <code>diffodil init</code> in your project's folder. Diffodil creates a folder named <code>.diffodil</code> there. Don't publish it, because it contains code of the game.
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
  .more {
    display: flex;
    flex-wrap: wrap;
    gap: 0.5rem 1.75rem;
    font-weight: 600;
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
  .scroll {
    overflow-x: auto;
  }
  table {
    border-collapse: collapse;
    width: 100%;
  }
  th,
  td {
    text-align: left;
    vertical-align: top;
    padding: 0.8rem 1rem;
  }
  thead th {
    font-family: var(--serif);
  }
  tbody tr {
    border-top: 1px solid var(--line);
  }
  tbody th {
    white-space: nowrap;
  }
  .limits > p,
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
  /* On a phone, each kind of game becomes a block of its own. */
  @media (max-width: 40rem) {
    thead {
      position: absolute;
      clip-path: inset(50%);
      width: 1px;
      height: 1px;
      overflow: hidden;
    }
    tr,
    tbody th,
    td {
      display: block;
    }
    td::before {
      content: attr(data-label);
      display: block;
      font-weight: 600;
    }
  }
</style>
