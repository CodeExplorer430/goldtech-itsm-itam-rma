import {
  fetchCurrentUser,
  gotoAndWaitIdle,
  loginAs,
  saveScreenshot,
  signOut,
} from "./helpers.mjs";

export async function runAuthAndTicketsFlows({ page, context, baseUrl, screenshotsDir }) {
  let createdTicketId = null;
  let juanRequesterId = null;
  let markTechnicianId = null;

  // -------------------------------------------------------------
  // Flow 1: Session & Login
  // -------------------------------------------------------------
  console.log("\n[Test 1] Navigate to portal and verify login dialog");
  await gotoAndWaitIdle(page, baseUrl);

  // Verify unauthenticated login form
  await page.waitForSelector("#auth-username", { timeout: 8000 });
  console.log("✓ Login form visible");

  console.log("[Test 1] Logging in as juan.requester...");
  await loginAs(page, "juan.requester", "RequesterPass123!", { roleText: "Requester" });
  console.log("✓ Authenticated session restored for juan.requester");

  const meData = await fetchCurrentUser(page);
  juanRequesterId = meData.id;
  console.log(`✓ Captured active requester UUID: ${juanRequesterId}`);

  await saveScreenshot(page, screenshotsDir, "01-login-success.png");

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
  await page.waitForSelector('h1:has-text("New Support Request")');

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

  await saveScreenshot(page, screenshotsDir, "02-ticket-created.png");

  // -------------------------------------------------------------
  // Flow 4: Ticket Queue & Detail Verification
  // -------------------------------------------------------------
  console.log("\n[Test 4] Verify persisted ticket appears in queue and detail view");
  await gotoAndWaitIdle(page, baseUrl);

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

  await saveScreenshot(page, screenshotsDir, "03-ticket-detail.png");

  // -------------------------------------------------------------
  // Flow 5: Authorized Technician Manual Intake
  // -------------------------------------------------------------
  console.log("\n[Test 5] Test authorized technician manual intake");
  await signOut(page);
  await loginAs(page, "mark.technician", "TechnicianPass123!", { roleText: "Technician" });
  const techMe = await fetchCurrentUser(page);
  markTechnicianId = techMe.id;
  console.log(`✓ Logged in as mark.technician (${markTechnicianId})`);

  await page.goto(`${baseUrl}/manual-intake`);
  await page.waitForSelector('h1:has-text("Record Phone or Walk-In Request")');

  // Select Phone channel
  await page.click('button:has-text("Phone")');
  // Search and pick enabled requester juan.requester via directory picker
  await page.fill("#manual-requester-id", "juan.requester");
  await page.locator('[role="option"]', { hasText: "juan.requester" }).first().click();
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

  await page.waitForSelector('text=Support request recorded');
  await saveScreenshot(page, screenshotsDir, "04-technician-intake-receipt.png");

  // -------------------------------------------------------------
  // Flow 6: Cross-User Isolation (Deny unauthorized ticket access)
  // -------------------------------------------------------------
  console.log("\n[Test 6] Test cross-user isolation: Maria cannot view Juan's ticket");
  await signOut(page);
  await loginAs(page, "maria.requester", "RequesterPass123!");

  // Navigate directly to juan's ticket
  await page.goto(`${baseUrl}/tickets/${createdTicketId}`);
  await page.waitForSelector('text=Support Request Not Found', { timeout: 5000 });
  console.log("✓ Cross-user access denied: Maria received 404 Support Request Not Found");

  await saveScreenshot(page, screenshotsDir, "05-cross-user-denied.png");

  // -------------------------------------------------------------
  // Flow 7: Session Revocation / Logout
  // -------------------------------------------------------------
  console.log("\n[Test 7] Test session logout and authentication gate");
  await signOut(page);
  console.log("✓ User successfully signed out and returned to authentication gate");

  const meAfterLogout = await page.evaluate(async () => {
    const res = await fetch("/api/v1/auth/me", { credentials: "include" });
    return res.status;
  });
  if (meAfterLogout !== 401) {
    throw new Error(`Expected 401 after logout, got ${meAfterLogout}`);
  }
  console.log("✓ Revoked session confirmed: GET /api/v1/auth/me returns 401");

  await saveScreenshot(page, screenshotsDir, "06-logged-out.png");

  // -------------------------------------------------------------
  // Flow 8: Network Failure & Offline Resilience
  // -------------------------------------------------------------
  console.log("\n[Test 8] Test offline network resilience (fail-closed)");
  await loginAs(page, "juan.requester", "RequesterPass123!");

  await page.goto(`${baseUrl}/tickets/new`);
  await page.waitForSelector('h1:has-text("New Support Request")');

  await page.fill("#ticket-title-input", "Offline network test ticket");
  await page.fill("#ticket-desc-input", "This submission should fail cleanly without fake success.");

  // Simulate browser offline
  await context.setOffline(true);
  await page.click('button[type="submit"]');

  // Verify error banner is displayed
  await page.waitForSelector('text=Could not submit your support request', { timeout: 5000 });
  console.log("✓ Network failure displayed clean error banner without artificial navigation");

  await context.setOffline(false);
  await saveScreenshot(page, screenshotsDir, "07-offline-resilience.png");

  return { createdTicketId, juanRequesterId, markTechnicianId };
}
