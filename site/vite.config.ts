import adapter from "@sveltejs/adapter-static";
import { sveltekit } from "@sveltejs/kit/vite";
import { defineConfig } from "vite";

export default defineConfig({
  plugins: [sveltekit({ adapter: adapter({ fallback: "404.html" }) })],
  // The guide lies beside the tool's source, so that both print the same text.
  server: { fs: { allow: [".."] } },
});
