import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { resolvePortalUrl } from "./src/lib/portalUrl.ts";

const dirname = path.dirname(fileURLToPath(import.meta.url));

export default defineConfig(({ command, mode }) => {
  if (command === "build") {
    const fileEnv = loadEnv(mode, dirname, "VITE_");
    const rawPortalUrl = process.env.VITE_PORTAL_URL ?? fileEnv.VITE_PORTAL_URL;
    const approvedOriginsRaw =
      process.env.VITE_APPROVED_PORTAL_ORIGINS ?? fileEnv.VITE_APPROVED_PORTAL_ORIGINS;
    resolvePortalUrl(rawPortalUrl, { isDev: false, approvedOriginsRaw });
  }

  return {
    plugins: [react(), tailwindcss()],
    resolve: { alias: { "@": path.resolve(dirname, "./src") } },
    server: {
      host: "127.0.0.1",
      port: 5174,
    },
  };
});
