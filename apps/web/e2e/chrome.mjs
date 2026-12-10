import fs from "node:fs";

const DEFAULT_SYSTEM_CHROME_PATH = "/usr/bin/google-chrome";

export function resolveChromeExecutablePath() {
  return (
    process.env.PLAYWRIGHT_CHROME_PATH ||
    (fs.existsSync(DEFAULT_SYSTEM_CHROME_PATH) ? DEFAULT_SYSTEM_CHROME_PATH : undefined)
  );
}

export function getChromiumLaunchOptions(extra = {}) {
  const executablePath = resolveChromeExecutablePath();
  return {
    headless: true,
    ...(executablePath ? { executablePath } : {}),
    ...extra,
  };
}
