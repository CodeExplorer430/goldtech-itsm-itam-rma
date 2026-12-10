import { chromium } from "playwright";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { ensureScreenshotsDir } from "./flows/helpers.mjs";
import { runAuthAndTicketsFlows } from "./flows/authAndTickets.mjs";
import { runAiCapabilityFlow, runRequesterPrivacyFlow } from "./flows/aiAndPrivacy.mjs";
import { runAssetsRmaReportsFlows } from "./flows/assetsRmaReports.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const screenshotsDir = path.join(__dirname, "screenshots");

ensureScreenshotsDir(screenshotsDir);

const BASE_URL = process.env.BASE_URL || "https://localhost:5173";

async function run() {
  console.log("=== Starting Goldtech Browser E2E Automation Suite ===");
  const executablePath =
    process.env.PLAYWRIGHT_CHROME_PATH ||
    (fs.existsSync("/usr/bin/google-chrome") ? "/usr/bin/google-chrome" : undefined);

  const browser = await chromium.launch({
    headless: true,
    ...(executablePath ? { executablePath } : {}),
  });

  const context = await browser.newContext({
    viewport: { width: 1440, height: 900 },
    ignoreHTTPSErrors: true,
  });

  const page = await context.newPage();

  page.on("console", (msg) => console.log("PAGE LOG:", msg.type(), msg.text()));
  page.on("pageerror", (err) => console.log("PAGE ERROR:", err.message));
  page.on("requestfailed", (req) => console.log("REQ FAILED:", req.method(), req.url(), req.failure()?.errorText));
  page.on("response", (res) => {
    if (res.status() >= 400) {
      console.log("RES ERROR:", res.status(), res.url());
    }
  });

  try {
    const { createdTicketId, markTechnicianId } = await runAuthAndTicketsFlows({
      page,
      context,
      baseUrl: BASE_URL,
      screenshotsDir,
    });

    await runAiCapabilityFlow({ page, baseUrl: BASE_URL });

    await runAssetsRmaReportsFlows({
      page,
      baseUrl: BASE_URL,
      screenshotsDir,
    });

    await runRequesterPrivacyFlow({
      page,
      baseUrl: BASE_URL,
      createdTicketId,
      markTechnicianId,
    });

    console.log("\n============================================================");
    console.log("✅ ALL 13 BROWSER E2E TESTS PASSED WITH AUTHENTIC BACKEND & DB!");
    console.log("============================================================");
  } finally {
    await browser.close();
  }
}

run().catch((err) => {
  console.error("❌ E2E Automation Failed:", err);
  process.exit(1);
});
