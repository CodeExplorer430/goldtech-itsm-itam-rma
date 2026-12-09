import fs from "node:fs";
import path from "node:path";

export function ensureScreenshotsDir(screenshotsDir) {
  if (!fs.existsSync(screenshotsDir)) {
    fs.mkdirSync(screenshotsDir, { recursive: true });
  }
}

export async function saveScreenshot(page, screenshotsDir, filename) {
  await page.screenshot({ path: path.join(screenshotsDir, filename) });
}

export async function loginAs(page, username, password, { roleText, timeout = 8000 } = {}) {
  await page.fill("#auth-username", username);
  await page.fill("#auth-password", password);
  await page.click('button[type="submit"]');
  await page.waitForSelector(`text=${username}`, { timeout });
  if (roleText) {
    await page.waitForSelector(`text=${roleText}`, { timeout });
  }
}

export async function signOut(page) {
  await page.click('button:has-text("Sign Out")');
  await page.waitForSelector("#auth-username");
}

export async function fetchCurrentUser(page) {
  return page.evaluate(async () => {
    const res = await fetch("/api/v1/auth/me", { credentials: "include" });
    return res.json();
  });
}

export async function gotoAndWaitIdle(page, url) {
  await page.goto(url);
  await page.waitForLoadState("networkidle");
}
