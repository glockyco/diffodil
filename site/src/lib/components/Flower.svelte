<script lang="ts">
  // A daffodil as a botanical drawing. Its trumpet has the color that marks what is yours.
  const petals = [0, 60, 120, 180, 240, 300];
  const frill = Array.from({ length: 97 }, (_, i) => {
    const angle = (i / 96) * 2 * Math.PI;
    const radius = 27 + 2.6 * Math.sin(angle * 12);
    return `${i ? "L" : "M"}${(radius * Math.cos(angle)).toFixed(1)} ${(radius * Math.sin(angle)).toFixed(1)}`;
  }).join("");
  const folds = Array.from({ length: 24 }, (_, i) => {
    const angle = (i / 24) * 2 * Math.PI;
    return { x: Math.cos(angle), y: Math.sin(angle) };
  });
</script>

<svg viewBox="0 0 260 520" aria-hidden="true">
  <g class="leaves">
    <path d="M118 512C100 430 66 330 34 262C30 253 38 252 43 260C84 322 120 420 130 512Z" />
    <path d="M116 508C99 432 70 340 41 266" class="vein" />
    <path d="M140 512C150 420 178 300 220 214C225 205 232 210 229 219C200 318 166 424 154 512Z" />
    <path d="M147 508C158 424 188 312 224 220" class="vein" />
    <path d="M128 512C130 440 128 392 116 338C114 329 121 328 124 336C142 392 144 446 142 512Z" />
  </g>
  <path class="stem" d="M137 512C139 400 141 300 137 218C136 196 134 178 131 160" />
  <path class="stem inner" d="M137 512C139 400 141 300 137 218C136 196 134 178 131 160" />
  <path class="spathe" d="M136 226C122 214 116 196 119 178C128 190 137 202 141 222Z" />
  <g transform="translate(128 118) rotate(-9) scale(1.06 1)">
    {#each petals as angle}
      <g transform="rotate({angle})">
        <path class="petal" d="M0 -8C-27 -26 -33 -66 -4 -104C-2 -107 2 -107 4 -104C33 -66 27 -26 0 -8Z" />
        <path class="vein" d="M0 -26C-1 -52 -1 -76 0 -96M-9 -30C-15 -52 -13 -72 -5 -88M9 -30C15 -52 13 -72 5 -88" />
      </g>
    {/each}
    <path class="trumpet" d={frill + "Z"} />
    {#each folds as { x, y }}
      <line class="fold" x1={x * 13} y1={y * 13} x2={x * 24.5} y2={y * 24.5} />
    {/each}
    <circle class="throat" r="12" />
    {#each [0, 60, 120, 180, 240, 300] as angle}
      <circle class="anther" cx={6 * Math.cos((angle * Math.PI) / 180)} cy={6 * Math.sin((angle * Math.PI) / 180)} r="1.7" />
    {/each}
  </g>
</svg>

<style>
  svg {
    display: block;
    width: 100%;
    height: auto;
    stroke: var(--ink);
    stroke-width: 1.1;
    stroke-linejoin: round;
    stroke-linecap: round;
    fill: none;
  }
  .leaves path:not(.vein),
  .spathe {
    fill: var(--leaf-wash);
  }
  .stem {
    stroke: var(--ink);
    stroke-width: 7;
  }
  .inner {
    stroke: var(--leaf-wash);
    stroke-width: 4.8;
  }
  .petal {
    fill: var(--sheet);
  }
  .vein,
  .fold {
    stroke-width: 0.6;
    opacity: 0.6;
  }
  .trumpet {
    fill: var(--yours);
  }
  .fold {
    stroke: var(--on-yours);
  }
  .trumpet,
  .throat {
    stroke: light-dark(var(--ink), #14191a);
  }
  .throat {
    fill: light-dark(#d99a1c, #a87710);
  }
  .anther {
    fill: var(--on-yours);
    stroke: none;
  }
</style>
