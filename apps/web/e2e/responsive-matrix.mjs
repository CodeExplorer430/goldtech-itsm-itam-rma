import { chromium } from "playwright";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const screenshotsDir = path.join(__dirname, "screenshots", "matrix");

if (!fs.existsSync(screenshotsDir)) {
  fs.mkdirSync(screenshotsDir, { recursive: true });
}

const BASE_URL = process.env.BASE_URL || "https://localhost:5173";

const VIEWPORTS = [
  { name: "360x640-mobile-small", width: 360, height: 640, isMobile: true },
  { name: "393x852-mobile-standard", width: 393, height: 852, isMobile: true },
  { name: "768x1024-tablet-portrait", width: 768, height: 1024, isMobile: false },
  { name: "1024x768-tablet-landscape", width: 1024, height: 768, isMobile: false },
  { name: "1280x800-laptop-standard", width: 1280, height: 800, isMobile: false },
  { name: "1440x900-desktop-highdensity", width: 1440, height: 900, isMobile: false },
  { name: "1920x1080-workstation-fhd", width: 1920, height: 1080, isMobile: false },
];

async function runMatrix() {
  console.log("=== Starting Goldtech 7-Viewport Responsive Matrix Suite ===");
  console.log(`Target URL: ${BASE_URL}`);

  const executablePath =
    process.env.PLAYWRIGHT_CHROME_PATH ||
    (fs.existsSync("/usr/bin/google-chrome") ? "/usr/bin/google-chrome" : undefined);

  const browser = await chromium.launch({
    headless: true,
    ...(executablePath ? { executablePath } : {}),
  });

  let allPassed = true;
  let authStorageState = null;

  try {
    for (const vp of VIEWPORTS) {
      console.log(`\n--- Testing Viewport: ${vp.name} (${vp.width}x${vp.height}) ---`);

      // 1. Check unauthenticated Login layout without triggering rate limits
      const loginContext = await browser.newContext({
        viewport: { width: vp.width, height: vp.height },
        ignoreHTTPSErrors: true,
      });
      const loginPage = await loginContext.newPage();
      await loginPage.goto(BASE_URL, { waitUntil: "networkidle" });

      const loginOverflow = await loginPage.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth;
      });

      if (loginOverflow) {
        console.error(`FAIL: Viewport ${vp.name} has horizontal body overflow on Login!`);
        allPassed = false;
      } else {
        console.log(`✓ Zero horizontal overflow on login (${vp.width}px)`);
      }

      await loginPage.screenshot({
        path: path.join(screenshotsDir, `${vp.name}-01-login.png`),
      });

      if (!authStorageState) {
        await loginPage.fill("#auth-username", "juan.requester");
        await loginPage.fill("#auth-password", "RequesterPass123!");
        await loginPage.click('button[type="submit"]');
        await loginPage.waitForSelector("header", { timeout: 8000 });
        authStorageState = await loginContext.storageState();
      }
      await loginContext.close();

      // 2. Check authenticated shell layout using restored session state
      const context = await browser.newContext({
        viewport: { width: vp.width, height: vp.height },
        storageState: authStorageState,
        ignoreHTTPSErrors: true,
      });

      const page = await context.newPage();
      await page.goto(BASE_URL, { waitUntil: "networkidle" });

      // Wait for authenticated header
      await page.waitForSelector("header", { timeout: 8000 });

      // Check horizontal overflow on authenticated shell
      const authOverflow = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth;
      });

      if (authOverflow) {
        console.error(`FAIL: Viewport ${vp.name} has horizontal body overflow on Ticket Queue!`);
        allPassed = false;
      } else {
        console.log(`✓ Zero horizontal overflow on authenticated queue (${vp.width}px)`);
      }

      // Check responsive navigation behavior
      if (vp.width < 768) {
        // Mobile hamburger toggle must be present
        const menuBtn = page.locator('button[aria-label="Open navigation menu"]');
        const hasMenu = await menuBtn.isVisible();
        if (!hasMenu) {
          console.error(`FAIL: Viewport ${vp.name} missing mobile navigation hamburger button!`);
          allPassed = false;
        } else {
          console.log(`✓ Mobile hamburger menu button verified`);
          // Open menu drawer
          await menuBtn.click();
          await page.waitForSelector('div[role="dialog"]', { timeout: 3000 });
          console.log(`✓ Mobile navigation drawer opened`);
          await page.screenshot({
            path: path.join(screenshotsDir, `${vp.name}-02-drawer-open.png`),
          });
          // Close drawer
          await page.click('button[aria-label="Close navigation"]');
          console.log(`✓ Mobile navigation drawer closed`);
        }
      } else {
        // Desktop sidebar must be visible
        const sidebar = page.locator("aside");
        const hasSidebar = await sidebar.isVisible();
        if (!hasSidebar) {
          console.error(`FAIL: Viewport ${vp.name} missing desktop sidebar!`);
          allPassed = false;
        } else {
          console.log(`✓ Desktop static sidebar verified`);
        }
      }

      // Capture main view screenshot
      await page.screenshot({
        path: path.join(screenshotsDir, `${vp.name}-03-authenticated-view.png`),
      });

      await context.close();
    }

    if (!allPassed) {
      throw new Error("One or more viewports failed responsive compliance!");
    }

    console.log("\n=======================================================");
    console.log("✓ SUCCESS: All 7 viewports passed zero-overflow & responsive criteria!");
    console.log(`Screenshots written to: ${screenshotsDir}`);
    console.log("=======================================================");
  } finally {
    await browser.close();
  }
}

runMatrix().catch((err) => {
  console.error("Responsive matrix failed:", err.message);
  process.exit(1);
});
