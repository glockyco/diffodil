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
  title="Diffodil: see what a game update breaks in your mod, wiki or database"
  description="A command-line tool for coding agents. After a Unity game updates, it shows what changed and which of your mods, docs and wiki pages that affects."
  path="/"
/>

<div class="hero wrap">
  <div class="words">
    <h1>Your game updated. Your agent finds what broke.</h1>
    <p class="lead">
      Diffodil compares two builds of a Unity game and shows your coding agent which of your mods,
      docs and wiki pages are out of date. It only reads the game's files and never
      changes them.
    </p>
    <div class="setup">
      <p><strong>Tell your agent this in your project's folder:</strong></p>
      <Copy text={setup} label="the prompt" />
      <p class="quiet">
        Works with any agent that can run commands. Or <a href="#install">install it yourself</a>.
      </p>
    </div>
  </div>
  <figure class="sheet">
    <Flower />
    <figcaption>
      <strong>{sample.game}</strong>
      <span>build {sample.old} to {sample.new}</span>
      <span>{sample.changes.length} changes found</span>
      <span><span class="yours">yellow</span> is always yours</span>
    </figcaption>
  </figure>
</div>

<section class="wrap demo">
  <h2>One sentence, seven files repaired</h2>
  <p class="lead">
    We updated Bulb &amp; Barrow, a small game invented for this test, and gave an agent one
    sentence: “{sample.session.prompt.replaceAll("`", "")}” Here are three of its repairs.
  </p>
  <Record
    name="Stall.Sell"
    path="mods/SalesLog/SalesLog.cs"
    line="The mod asks for a parameter that no longer exists, so its patch fails."
  />
  <Record
    name="Garden.Water"
    path="docs/watering.md"
    line="The page tells players to water three times a day. Now only the first time counts."
  />
  <Record name="bulbs/king_alfred" path="wiki/King Alfred.md" line="The table shows the old price." />
  <p>
    {sample.session.model} needed {sample.session.seconds} seconds. It repaired all seven files that
    were out of date, and left <span class="yours">docs/stall.md</span> alone: the page names a method
    that changed, but what it says is still true. It also wrote down why each of the
    {sample.changes.length} changes needed work or not.
  </p>
  <p class="more">
    <a href="/sample">See all {sample.changes.length} changes</a>
    <a href="/session">Read the whole session</a>
  </p>
</section>

<section class="wrap how">
  <h2>How an update goes</h2>
  <ol>
    <li>
      <h3>Keep the old build</h3>
      <p>
        Steam deletes the old files when a game updates. <code>diffodil init</code> keeps a copy of the
        code, and every later check keeps the build it sees. Set it up before the next update.
      </p>
    </li>
    <li>
      <h3>Check</h3>
      <p>
        <code>diffodil check</code> lists mods that no longer fit, then changes that your files
        depend on, then all others. The answer is short, so the agent can read all of it.
      </p>
    </li>
    <li>
      <h3>Look closer</h3>
      <p>
        <code>diffodil show</code> gives the C# or the values before and after, also for something that
        did not change.
      </p>
    </li>
    <li>
      <h3>Write it down</h3>
      <p>
        <code>diffodil done</code> records what was handled and why. You read these notes, and
        another session continues where this one stopped.
      </p>
    </li>
  </ol>
</section>

<section class="wrap limits">
  <h2>What it can compare</h2>
  <div class="scroll sheet">
    <table>
      <thead>
        <tr><th scope="col">Your game</th><th scope="col">Code</th><th scope="col">Mods</th></tr>
      </thead>
      <tbody>
        <tr>
          <th scope="row">Unity with Mono</th>
          <td data-label="Code">Every change, with the C# before and after</td>
          <td data-label="Mods">Checks that they still fit</td>
        </tr>
        <tr>
          <th scope="row">Unity with IL2CPP</th>
          <td data-label="Code">
            Methods that possibly changed, without C#. About half of them really did. Games with a
            metadata version above 106 can't be compared yet.
          </td>
          <td data-label="Mods">Checks that they still fit, after you started the game once</td>
        </tr>
      </tbody>
    </table>
  </div>
  <p>
    It also compares data that you extract from the game, as SQLite files or folders of JSON files.
    For Mono games it lists new fields in the code that an export may have to read.
    A change on a game's server is in no file, so no tool can see it there.
    <a href="/guide#limits">All limits</a>
  </p>
</section>

<section class="wrap install" id="install">
  <h2>Install it yourself</h2>
  <div class="ways">
    <div>
      <h3>macOS (Apple silicon) and Linux</h3>
      <Copy text="curl -fsSL https://diffodil.glockyco.com/install.sh | sh" label="the command for macOS and Linux" />
    </div>
    <div>
      <h3>Windows</h3>
      <Copy text="irm https://diffodil.glockyco.com/install.ps1 | iex" label="the command for Windows" />
    </div>
    <div>
      <h3>With the .NET 10 SDK</h3>
      <Copy text="dotnet tool install --global Diffodil" label="the command for .NET" />
    </div>
  </div>
  <p>
    Then run <code>diffodil init</code> in your project's folder. The scripts put one program into a
    folder of your user account and need no administrator rights.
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
  figure {
    margin: 0;
    padding: 1.2rem 1.5rem 0;
    box-shadow: 0 1px 2px rgb(0 0 0 / 8%), 0 12px 32px -18px rgb(0 0 0 / 35%);
    rotate: 1.2deg;
  }
  figcaption {
    display: grid;
    width: 13rem;
    margin: -3.2rem -0.6rem 1rem auto;
    position: relative;
    padding: 0.7rem 0.9rem;
    border: 1px solid var(--line);
    background: var(--sheet);
    font: 0.88rem/1.5 var(--serif);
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
    figure {
      width: min(17rem, 80%);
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
