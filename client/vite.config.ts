/// <reference types="vitest/config" />
import path from "node:path";
import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// Dev-proxy decision (m4.md): the browser only ever talks to the SPA origin;
// Vite forwards /api/* to the gateway → same-origin in dev, so the HttpOnly
// refresh cookie (SameSite=Strict) just works and no CORS is needed.
// Under Aspire, AddNpmApp injects the gateway URL + PORT; standalone `npm run dev`
// falls back to the gateway's launchSettings port.
const gatewayUrl =
  process.env.services__gateway__http__0 ?? "http://localhost:5178";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { "@": path.resolve(__dirname, "./src") },
  },
  server: {
    port: process.env.PORT ? Number(process.env.PORT) : 5173,
    strictPort: true,
    proxy: {
      "/api": { target: gatewayUrl, changeOrigin: true },
    },
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: "./src/test/setup.ts",
  },
});
