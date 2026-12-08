import { chromium } from "playwright";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const screenshotsDir = path.join(__dirname, "screenshots");

if (!fs.existsSync(screenshotsDir)) {
  fs.mkdirSync(screenshotsDir, { recursive: true });
}

const BASE_URL = "https://localhost:5173";

async function run() {
  console.log("=== Starting Goldtech Browser E2E Automation Suite ===");
  const browser = await chromium.launch({
    headless: true,
    executablePath: "/usr/bin/google-chrome",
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

  let createdTicketId = null;
  let juanRequesterId = null;

  try {
    // -------------------------------------------------------------
    // Flow 1: Session & Login
    // -------------------------------------------------------------
    console.log("\n[Test 1] Navigate to portal and verify login dialog");
    await page.goto(BASE_URL);
    await page.waitForLoadState("networkidle");

    // Verify unauthenticated login form
    await page.waitForSelector("#auth-username", { timeout: 8000 });
    console.log("✓ Login form visible");

    console.log("[Test 1] Logging in as juan.requester...");
    await page.fill("#auth-username", "juan.requester");
    await page.fill("#auth-password", "RequesterPass123!");
    await page.click('button[type="submit"]');

    // Wait for operator identity badge in top navigation
    await page.waitForSelector('text=juan.requester', { timeout: 8000 });
    await page.waitForSelector('text=Requester', { timeout: 8000 });
    console.log("✓ Authenticated session restored for juan.requester");

    const meData = await page.evaluate(async () => {
      const res = await fetch("/api/v1/auth/me", { credentials: "include" });
      return res.json();
    });
    juanRequesterId = meData.id;
    console.log(`✓ Captured active requester UUID: ${juanRequesterId}`);

    await page.screenshot({ path: path.join(screenshotsDir, "01-login-success.png") });

    // -------------------------------------------------------------
    // Flow 2: Cookie & Anti-Forgery
    // -------------------------------------------------------------
    console.log("\n[Test 2] Verify __Host-Goldtech session cookie");
    const cookies = await context.cookies();
    const sessionCookie = cookies.find((c) => c.name === "__Host-Goldtech");
    if (!sessionCookie) {
      throw new Error("Missing __Host-Goldtech cookie!");
    }
    console.log("✓ __Host-Goldtech cookie present:", sessionCookie.name);

    // -------------------------------------------------------------
    // Flow 3: Persisted Ticket Submission
    // -------------------------------------------------------------
    console.log("\n[Test 3] Create a persisted support ticket via Web channel");
    await page.click('a[href="/tickets/new"]');
    await page.waitForSelector('h1:has-text("Submit Support Ticket")');

    await page.fill("#ticket-title-input", "VPN disconnects intermittently during remote shift");
    await page.fill(
      "#ticket-desc-input",
      "Connecting from home fiber line, connection drops every 15 minutes after IP lease renewal. Tested DNS and interface resets."
    );

    // Intercept POST /api/v1/tickets to verify request headers and status
    const [ticketResponse] = await Promise.all([
      page.waitForResponse((res) => res.url().includes("/api/v1/tickets") && res.request().method() === "POST"),
      page.click('button[type="submit"]'),
    ]);

    if (ticketResponse.status() !== 200 && ticketResponse.status() !== 201) {
      throw new Error(`Ticket creation failed with HTTP ${ticketResponse.status()}`);
    }

    const ticketData = await ticketResponse.json();
    createdTicketId = ticketData.id;
    console.log(`✓ Ticket persisted with server UUID: ${createdTicketId}, Version: ${ticketData.version}`);

    // Verify X-CSRF-TOKEN and Idempotency-Key on the request
    const reqHeaders = ticketResponse.request().headers();
    if (!reqHeaders["x-csrf-token"]) {
      throw new Error("X-CSRF-TOKEN missing from ticket creation request!");
    }
    if (!reqHeaders["idempotency-key"]) {
      throw new Error("Idempotency-Key missing from ticket creation request!");
    }
    console.log("✓ X-CSRF-TOKEN and Idempotency-Key headers verified on POST request");

    await page.screenshot({ path: path.join(screenshotsDir, "02-ticket-created.png") });

    // -------------------------------------------------------------
    // Flow 4: Ticket Queue & Detail Verification
    // -------------------------------------------------------------
    console.log("\n[Test 4] Verify persisted ticket appears in queue and detail view");
    await page.goto(BASE_URL);
    await page.waitForLoadState("networkidle");

    const ticketLink = page.locator(`a[href="/tickets/${createdTicketId}"]:visible`).first();
    await ticketLink.waitFor({ timeout: 5000 });
    console.log("✓ Persisted ticket found in high-density queue table");

    // Click ticket link to open detail view
    await ticketLink.click();
    await page.waitForURL(`**/tickets/${createdTicketId}`);
    await page.waitForSelector(`text=VPN disconnects intermittently during remote shift`);
    await page.waitForSelector(`text=Open`);
    console.log("✓ Ticket detail view loaded with status Open");

    // Verify activity history shows the 'create' event
    await page.waitForSelector('text=create');
    console.log("✓ Audit event log verified in ticket timeline");

    await page.screenshot({ path: path.join(screenshotsDir, "03-ticket-detail.png") });

    // -------------------------------------------------------------
    // Flow 5: Authorized Technician Manual Intake
    // -------------------------------------------------------------
    console.log("\n[Test 5] Test authorized technician manual intake");
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");

    // Login as mark.technician
    await page.fill("#auth-username", "mark.technician");
    await page.fill("#auth-password", "TechnicianPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector('text=mark.technician');
    await page.waitForSelector('text=Technician');
    console.log("✓ Logged in as mark.technician");

    await page.goto(`${BASE_URL}/manual-intake`);
    await page.waitForSelector('h1:has-text("Operator-Assisted Service Intake")');

    // Select Phone channel
    await page.click('button:has-text("Phone")');
    // Beneficiary requester UUID for juan.requester
    await page.fill("#manual-requester-id", juanRequesterId);
    await page.fill("#manual-ticket-title", "Keyboard liquid spill replacement");
    await page.fill(
      "#manual-ticket-desc",
      "Employee spilled water on keyboard during shift. Unit needs immediate replacement."
    );

    const [intakeResponse] = await Promise.all([
      page.waitForResponse((res) => res.url().includes("/api/v1/tickets") && res.request().method() === "POST"),
      page.click('button[type="submit"]'),
    ]);

    if (intakeResponse.status() !== 200 && intakeResponse.status() !== 201) {
      throw new Error(`Technician intake failed with HTTP ${intakeResponse.status()}`);
    }

    const intakeData = await intakeResponse.json();
    console.log(`✓ Technician assisted intake succeeded: Ticket ${intakeData.id}`);

    await page.waitForSelector('text=Ticket Successfully Registered in Monolith');
    await page.screenshot({ path: path.join(screenshotsDir, "04-technician-intake-receipt.png") });

    // -------------------------------------------------------------
    // Flow 6: Cross-User Isolation (Deny unauthorized ticket access)
    // -------------------------------------------------------------
    console.log("\n[Test 6] Test cross-user isolation: Maria cannot view Juan's ticket");
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");

    // Login as maria.requester
    await page.fill("#auth-username", "maria.requester");
    await page.fill("#auth-password", "RequesterPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector('text=maria.requester');

    // Navigate directly to juan's ticket
    await page.goto(`${BASE_URL}/tickets/${createdTicketId}`);
    await page.waitForSelector('text=Ticket Not Found', { timeout: 5000 });
    console.log("✓ Cross-user access denied: Maria received 404 Ticket Not Found");

    await page.screenshot({ path: path.join(screenshotsDir, "05-cross-user-denied.png") });

    // -------------------------------------------------------------
    // Flow 7: Session Revocation / Logout
    // -------------------------------------------------------------
    console.log("\n[Test 7] Test session logout and authentication gate");
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");
    console.log("✓ User successfully signed out and returned to authentication gate");

    const meAfterLogout = await page.evaluate(async () => {
      const res = await fetch("/api/v1/auth/me", { credentials: "include" });
      return res.status;
    });
    if (meAfterLogout !== 401) {
      throw new Error(`Expected 401 after logout, got ${meAfterLogout}`);
    }
    console.log("✓ Revoked session confirmed: GET /api/v1/auth/me returns 401");

    await page.screenshot({ path: path.join(screenshotsDir, "06-logged-out.png") });

    // -------------------------------------------------------------
    // Flow 8: Network Failure & Offline Resilience
    // -------------------------------------------------------------
    console.log("\n[Test 8] Test offline network resilience (fail-closed)");
    // Login as juan.requester again
    await page.fill("#auth-username", "juan.requester");
    await page.fill("#auth-password", "RequesterPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector('text=juan.requester');

    await page.goto(`${BASE_URL}/tickets/new`);
    await page.waitForSelector('h1:has-text("Submit Support Ticket")');

    await page.fill("#ticket-title-input", "Offline network test ticket");
    await page.fill("#ticket-desc-input", "This submission should fail cleanly without fake success.");

    // Simulate browser offline
    await context.setOffline(true);
    await page.click('button[type="submit"]');

    // Verify error banner is displayed
    await page.waitForSelector('text=Failed to communicate with the ticket creation endpoint', { timeout: 5000 });
    console.log("✓ Network failure displayed clean error banner without artificial navigation");

    await context.setOffline(false);
    await page.screenshot({ path: path.join(screenshotsDir, "07-offline-resilience.png") });

    console.log("\n============================================================");
    console.log("✅ ALL BROWSER E2E TESTS PASSED WITH AUTHENTIC BACKEND & DB!");
    console.log("============================================================");
  } finally {
    await browser.close();
  }
}

run().catch((err) => {
  console.error("❌ E2E Automation Failed:", err);
  process.exit(1);
});
