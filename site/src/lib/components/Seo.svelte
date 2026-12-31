<script lang="ts">
  let { title, description, path }: { title: string; description: string; path: string } = $props();
  const url = $derived(`https://diffodil.glockyco.com${path}`);
</script>

<svelte:head>
  <title>{title}</title>
  <meta name="description" content={description} />
  <link rel="canonical" href={url} />
  <meta property="og:type" content="website" />
  <meta property="og:site_name" content="Diffodil" />
  <meta property="og:title" content={title} />
  <meta property="og:description" content={description} />
  <meta property="og:url" content={url} />
  <meta property="og:image" content="https://diffodil.glockyco.com/og.png" />
  <meta property="og:image:width" content="1200" />
  <meta property="og:image:height" content="630" />
  <meta property="og:image:alt" content="A drawn daffodil beside the name Diffodil" />
  <meta name="twitter:card" content="summary_large_image" />
</svelte:head>
