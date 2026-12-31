import guide from "../../../../src/Diffodil/guide.md?raw";

export const prerender = true;

export const GET = () =>
  new Response(guide, { headers: { "content-type": "text/markdown; charset=utf-8" } });
