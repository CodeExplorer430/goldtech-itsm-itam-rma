import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import path from "node:path";
import { readFileSync, existsSync } from "node:fs";
import { fileURLToPath } from "node:url";

const dirname = path.dirname(fileURLToPath(import.meta.url));

const tlsKey = process.env.GOLDTECH_WEB_TLS_KEY;
const tlsCert = process.env.GOLDTECH_WEB_TLS_CERT;
const httpsOptions =
  tlsKey && tlsCert && existsSync(tlsKey) && existsSync(tlsCert)
    ? {
        key: readFileSync(tlsKey),
        cert: readFileSync(tlsCert),
      }
    : undefined;

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: { alias: { "@": path.resolve(dirname, "./src") } },
  server: {
    host: "localhost",
    port: 5173,
    https: httpsOptions,
    proxy: {
      "/api": {
        target: process.env.VITE_BACKEND_URL || "https://localhost:7080",
        changeOrigin: false,
        secure: false,
      },
      "/health": {
        target: process.env.VITE_BACKEND_URL || "https://localhost:7080",
        changeOrigin: false,
        secure: false,
      },
    },
  },
});
