import { chromium } from "playwright";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const screenshotsDir = path.join(__dirname, "screenshots");

if (!fs.existsSync(screenshotsDir)) {
  fs.mkdirSync(screenshotsDir, { recursive: true });
}

const BASE_URL = process.env.BASE_URL || "https://localhost:5173";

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
  let markTechnicianId = null;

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
    const techMe = await page.evaluate(async () => {
      const res = await fetch("/api/v1/auth/me", { credentials: "include" });
      return res.json();
    });
    markTechnicianId = techMe.id;
    console.log(`✓ Logged in as mark.technician (${markTechnicianId})`);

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

    // -------------------------------------------------------------
    // Flow 9: AI Capability Contract, Pre-Send Consent Gate & Fail-Closed Preservation
    // -------------------------------------------------------------
    console.log("\n[Test 9] Verify GET /api/v1/ai/capabilities contract, consent gate, and input preservation");
    const [capResp] = await Promise.all([
      page.waitForResponse(
        (res) => res.url().includes("/api/v1/ai/capabilities") && res.request().method() === "GET"
      ),
      page.goto(`${BASE_URL}/tickets/new`),
    ]);
    if (capResp.status() !== 200) {
      throw new Error(`Expected 200 from GET /api/v1/ai/capabilities, got HTTP ${capResp.status()}`);
    }
    const aiCap = await capResp.json();
    if (
      typeof aiCap.enabled !== "boolean" ||
      typeof aiCap.external !== "boolean" ||
      typeof aiCap.qualified !== "boolean" ||
      typeof aiCap.consentRequired !== "boolean" ||
      "provider" in aiCap
    ) {
      throw new Error(`Unexpected DraftCapability payload: ${JSON.stringify(aiCap)}`);
    }
    console.log(`✓ Verified DraftCapability contract: ${JSON.stringify(aiCap)}`);

    const preservedDescription = "This submission should fail cleanly without fake success.";
    await page.fill("#ticket-title-input", "AI capability & consent contract check");
    await page.fill("#ticket-desc-input", preservedDescription);

    await page.waitForSelector('[data-testid="ai-presend-boundary-notice"]', { timeout: 5000 });
    await page.waitForFunction(
      () => !document.body.innerText.includes("Checking AI Boundary..."),
      null,
      { timeout: 6000 }
    );

    if (aiCap.enabled && !aiCap.qualified) {
      await page.waitForSelector('[data-testid="ai-unqualified-capability-notice"]', { timeout: 5000 });
    }
    if (await page.locator('button[type="submit"]').isDisabled()) {
      throw new Error("Manual ticket submission button must stay enabled regardless of AI qualification/enabled state!");
    }

    if (!aiCap.enabled) {
      const refineDisabled = await page.locator('button:has-text("Refine Description")').isDisabled();
      if (!refineDisabled) {
        throw new Error("Expected Refine Description button to be disabled when capability.enabled is false!");
      }
      if ((await page.locator("#ai-presend-consent").count()) !== 0) {
        throw new Error("Did not expect consent checkbox when AI is disabled!");
      }
      const failClosedCheck = await page.evaluate(async () => {
        const csrfRes = await fetch("/api/v1/auth/csrf", { credentials: "include" });
        const csrf = (await csrfRes.json()).token;
        const res = await fetch("/api/v1/ai/document-drafts", {
          method: "POST",
          credentials: "include",
          headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": csrf },
          body: JSON.stringify({
            task: "refine_ticket",
            sourceText: "Scanner failed at bay 2",
            language: "en",
            recordKind: "ticket",
            externalProcessingConsent: false,
          }),
        });
        let code = null;
        try {
          code = (await res.json()).code ?? null;
        } catch {
          code = null;
        }
        return { status: res.status, code };
      });
      if (failClosedCheck.status !== 503 && !(failClosedCheck.status === 403 && failClosedCheck.code === "ai_consent_required")) {
        throw new Error(`Expected fail-closed 503 or 403 ai_consent_required, got ${JSON.stringify(failClosedCheck)}`);
      }
      console.log(`✓ AI disabled state honored in UI and POST /api/v1/ai/document-drafts failed closed (${failClosedCheck.status})`);
    } else if (aiCap.consentRequired || aiCap.external) {
      let aiRequestsBeforeConsent = 0;
      const aiReqListener = (req) => {
        if (req.url().includes("/api/v1/ai/document-drafts")) {
          aiRequestsBeforeConsent++;
        }
      };
      page.on("request", aiReqListener);
      await page.click('button:has-text("Refine Description")');
      await page.waitForTimeout(300);
      if (aiRequestsBeforeConsent !== 0) {
        throw new Error("AI request was sent without explicit pre-send consent!");
      }
      console.log("✓ Pre-send boundary gate blocked transmission until explicit consent");

      await page.check("#ai-presend-consent");
      const [aiResp] = await Promise.all([
        page.waitForResponse((res) => res.url().includes("/api/v1/ai/document-drafts") && res.request().method() === "POST"),
        page.click('button:has-text("Send for AI Refinement")'),
      ]);
      page.off("request", aiReqListener);

      const sentPayload = aiResp.request().postDataJSON();
      if (sentPayload?.externalProcessingConsent !== true) {
        throw new Error(`Expected externalProcessingConsent: true, got ${JSON.stringify(sentPayload)}`);
      }

      const consentStillChecked = await page.isChecked("#ai-presend-consent");
      if (consentStillChecked) {
        throw new Error("Expected hasPreSendConsent checkbox to reset to false after refinement request completes!");
      }

      if (aiCap.external) {
        const noConsentCheck = await page.evaluate(async () => {
          const csrfRes = await fetch("/api/v1/auth/csrf", { credentials: "include" });
          const csrf = (await csrfRes.json()).token;
          const res = await fetch("/api/v1/ai/document-drafts", {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": csrf },
            body: JSON.stringify({
              task: "refine_ticket",
              sourceText: "Scanner failed at bay 2",
              language: "en",
              recordKind: "ticket",
              externalProcessingConsent: false,
            }),
          });
          const body = await res.json().catch(() => ({}));
          return { status: res.status, code: body.code ?? null };
        });
        if (noConsentCheck.status !== 403 || noConsentCheck.code !== "ai_consent_required") {
          throw new Error(`Expected 403 ai_consent_required for unconsented external draft, got ${JSON.stringify(noConsentCheck)}`);
        }
      }
      console.log(`✓ Consented AI draft request sent externalProcessingConsent=true and reset consent checkbox (status ${aiResp.status})`);
    } else {
      if ((await page.locator("#ai-presend-consent").count()) !== 0) {
        throw new Error("Did not expect external consent gate when capability certifies local-only with consentRequired=false");
      }
      const [aiResp] = await Promise.all([
        page.waitForResponse((res) => res.url().includes("/api/v1/ai/document-drafts") && res.request().method() === "POST"),
        page.click('button:has-text("Refine Description")'),
      ]);
      const sentPayload = aiResp.request().postDataJSON();
      if (sentPayload?.externalProcessingConsent !== false) {
        throw new Error(`Expected externalProcessingConsent: false for local AI, got ${JSON.stringify(sentPayload)}`);
      }
      console.log(`✓ Local-only AI draft request sent externalProcessingConsent=false (status ${aiResp.status})`);
    }

    const descAfterAiCheck = await page.inputValue("#ticket-desc-input");
    if (descAfterAiCheck !== preservedDescription) {
      throw new Error("Manual input was overwritten during AI contract check!");
    }
    console.log("✓ Manual ticket description preserved and manual submission remains enabled");

    // -------------------------------------------------------------
    // Flow 10: ITAM Asset Registration, 64-Hex QR Label & Technical Report (AssetAdmin)
    // -------------------------------------------------------------
    console.log("\n[Test 10] AssetAdmin ITAM register, QR labels & AssetDetail technical report");
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");

    await page.fill("#auth-username", "anna.assetadmin");
    await page.fill("#auth-password", "AssetAdminPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector("text=anna.assetadmin", { timeout: 8000 });

    await page.goto(`${BASE_URL}/assets/new`);
    await page.waitForSelector('h1:has-text("Register Internal IT Asset")');
    await page.fill("#asset-description-input", "Dell Latitude 5440 Logistics Scanner Host");
    await page.fill("#asset-location-input", "Lab Bay 2");
    await page.fill("#asset-specifications-input", "Intel Core i5, 16GB RAM, 512GB NVMe");

    const [assetCreateResp] = await Promise.all([
      page.waitForResponse((res) => res.url().includes("/api/v1/assets") && res.request().method() === "POST"),
      page.click('button[type="submit"]'),
    ]);
    if (assetCreateResp.status() !== 201 && assetCreateResp.status() !== 200) {
      throw new Error(`Asset registration failed with HTTP ${assetCreateResp.status()}`);
    }
    const createdAsset = await assetCreateResp.json();
    if (!createdAsset.serviceTag || !/^[0-9a-fA-F]{64}$/.test(createdAsset.qrToken || "")) {
      throw new Error(`Expected server-issued serviceTag and 64-hex qrToken, got ${createdAsset.serviceTag} / ${createdAsset.qrToken}`);
    }
    console.log(`✓ Registered asset ${createdAsset.serviceTag} with 64-hex qrToken`);

    await page.waitForURL(`**/assets/${createdAsset.id}`);
    await page.waitForSelector(`text=${createdAsset.serviceTag}`);
    await page.screenshot({ path: path.join(screenshotsDir, "08-asset-detail-qr.png") });

    await page.goto(`${BASE_URL}/assets/labels`);
    await page.waitForSelector(`text=${createdAsset.serviceTag}`, { timeout: 8000 });
    console.log("✓ Live QR Label Sheet rendered registered asset without static fixtures");

    // -------------------------------------------------------------
    // Flow 11: Customer RMA Intake & Service Report (ServiceStaff)
    // -------------------------------------------------------------
    console.log("\n[Test 11] ServiceStaff RMA Intake & Printable Service Report");
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");

    await page.fill("#auth-username", "carlos.servicestaff");
    await page.fill("#auth-password", "ServiceStaffPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector("text=carlos.servicestaff", { timeout: 8000 });

    await page.goto(`${BASE_URL}/rma/new`);
    await page.waitForSelector('h1:has-text("Customer Product RMA Intake")');
    await page.fill("#customer-reference-input", "RETAIL-CUST-2026-09");
    await page.fill("#product-model-input", "Epson TM-T82III Thermal Printer");
    await page.fill("#product-serial-input", "EP-TM82-99102");
    await page.fill("#intake-condition-input", "Light housing scuff; power adapter included");
    await page.fill("#reported-issue-input", "Auto-cutter jams intermittently after 20 receipts");

    const [rmaCreateResp] = await Promise.all([
      page.waitForResponse((res) => res.url().includes("/api/v1/product-service-cases") && res.request().method() === "POST"),
      page.click('button[type="submit"]'),
    ]);
    if (rmaCreateResp.status() !== 201 && rmaCreateResp.status() !== 200) {
      throw new Error(`RMA intake failed with HTTP ${rmaCreateResp.status()}`);
    }
    const createdRma = await rmaCreateResp.json();
    console.log(`✓ Registered RMA ${createdRma.rma?.reference} (Case #${createdRma.case?.number})`);

    await page.waitForURL(`**/rma/release/${createdRma.case.id}`);
    await page.waitForSelector(`text=${createdRma.rma.reference}`);
    await page.screenshot({ path: path.join(screenshotsDir, "09-rma-case-report.png") });

    // -------------------------------------------------------------
    // Flow 12: Executive Summary Paginated Metrics
    // -------------------------------------------------------------
    console.log("\n[Test 12] Verify Executive Summary report renders");
    await page.goto(`${BASE_URL}/reports`);
    await page.waitForSelector('h1:has-text("Operational Service Metrics")');
    await page.screenshot({ path: path.join(screenshotsDir, "10-executive-summary.png") });

    // -------------------------------------------------------------
    // Flow 13: PR #77 Requester Privacy, Technical Hiding & Stale Concurrency
    // -------------------------------------------------------------
    console.log("\n[Test 13] Verify PR #77 requester privacy, internal worklog filtering, and 412 conflict");
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");

    await page.fill("#auth-username", "sarah.supervisor");
    await page.fill("#auth-password", "SupervisorPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector("text=sarah.supervisor", { timeout: 8000 });

    const assignCheck = await page.evaluate(async ({ ticketId, techId }) => {
      const csrfRes = await fetch("/api/v1/auth/csrf", { credentials: "include" });
      const csrfData = await csrfRes.json();
      const csrf = csrfData.token;

      const tRes = await fetch(`/api/v1/tickets/${ticketId}`, { credentials: "include" });
      const tJson = await tRes.json();

      // Verify stale ETag returns 412 Precondition Failed
      const staleRes = await fetch(`/api/v1/tickets/${ticketId}/assign`, {
        method: "POST",
        credentials: "include",
        headers: {
          "Content-Type": "application/json",
          "X-CSRF-TOKEN": csrf,
          "Idempotency-Key": "e2e-stale-assign-check",
          "If-Match": '"999999"',
        },
        body: JSON.stringify({ technicianId: techId, note: "stale assign" }),
      });

      // Perform real assignment with internal supervisor note
      const assignRes = await fetch(`/api/v1/tickets/${ticketId}/assign`, {
        method: "POST",
        credentials: "include",
        headers: {
          "Content-Type": "application/json",
          "X-CSRF-TOKEN": csrf,
          "Idempotency-Key": "e2e-real-assign-check",
          "If-Match": `"${tJson.version}"`,
        },
        body: JSON.stringify({ technicianId: techId, note: "Internal supervisor triage note" }),
      });
      return { staleStatus: staleRes.status, assignStatus: assignRes.status };
    }, { ticketId: createdTicketId, techId: markTechnicianId });

    if (assignCheck.staleStatus !== 412) {
      throw new Error(`Expected 412 stale version guard, got HTTP ${assignCheck.staleStatus}`);
    }
    if (assignCheck.assignStatus !== 200) {
      throw new Error(`Expected 200 assign, got HTTP ${assignCheck.assignStatus}`);
    }
    console.log("✓ Verified HTTP 412 stale concurrency rejection and real ticket assignment");

    // Sign in as mark.technician: verify unassigned technician vs assigned technician visibility
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");
    await page.fill("#auth-username", "mark.technician");
    await page.fill("#auth-password", "TechnicianPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector("text=mark.technician", { timeout: 8000 });

    const unassignedTechCheck = await page.evaluate(async () => {
      const csrfRes = await fetch("/api/v1/auth/csrf", { credentials: "include" });
      const csrf = (await csrfRes.json()).token;

      const createRes = await fetch("/api/v1/tickets", {
        method: "POST",
        credentials: "include",
        headers: {
          "Content-Type": "application/json",
          "X-CSRF-TOKEN": csrf,
          "Idempotency-Key": "e2e-unassigned-tech-ticket",
        },
        body: JSON.stringify({
          title: "Technician self-reported unassigned ticket",
          description: "Checking unassigned technician technical visibility boundary.",
          sourceChannel: "Web",
        }),
      });
      const created = await createRes.json();
      const diagRes = await fetch(`/api/v1/tickets/${created.id}/diagnosis`, { credentials: "include" });
      return { createStatus: createRes.status, ticketId: created.id, diagStatus: diagRes.status };
    });

    if (unassignedTechCheck.createStatus !== 201 && unassignedTechCheck.createStatus !== 200) {
      throw new Error(`Expected 201 creating unassigned technician ticket, got ${unassignedTechCheck.createStatus}`);
    }
    if (unassignedTechCheck.diagStatus !== 403) {
      throw new Error(`Expected 403 on unassigned technician diagnosis read, got ${unassignedTechCheck.diagStatus}`);
    }

    await page.goto(`${BASE_URL}/tickets/${unassignedTechCheck.ticketId}`);
    await page.waitForSelector("text=Requester Privacy Policy", { timeout: 8000 });
    const unassignedText = await page.locator("main").innerText();
    if (
      unassignedText.includes("Technical Findings & Verified Diagnosis") ||
      unassignedText.includes("Technician Service Actions")
    ) {
      throw new Error("Unassigned technician UI leaked technical findings or technician controls!");
    }
    console.log("✓ Unassigned technician visibility restricted cleanly (Requester Privacy Policy shown, technical sections hidden, /diagnosis 403)");

    const techCheck = await page.evaluate(async (ticketId) => {
      const csrfRes = await fetch("/api/v1/auth/csrf", { credentials: "include" });
      const csrf = (await csrfRes.json()).token;

      let tRes = await fetch(`/api/v1/tickets/${ticketId}`, { credentials: "include" });
      let tJson = await tRes.json();

      const startRes = await fetch(`/api/v1/tickets/${ticketId}/start`, {
        method: "POST",
        credentials: "include",
        headers: {
          "Content-Type": "application/json",
          "X-CSRF-TOKEN": csrf,
          "Idempotency-Key": "e2e-start-work-check",
          "If-Match": `"${tJson.version}"`,
        },
        body: JSON.stringify({ note: "Internal diagnostic bench note" }),
      });

      tRes = await fetch(`/api/v1/tickets/${ticketId}`, { credentials: "include" });
      tJson = await tRes.json();

      const logRes = await fetch(`/api/v1/tickets/${ticketId}/worklogs`, {
        method: "POST",
        credentials: "include",
        headers: {
          "Content-Type": "application/json",
          "X-CSRF-TOKEN": csrf,
          "Idempotency-Key": "e2e-worklog-check",
          "If-Match": `"${tJson.version}"`,
        },
        body: JSON.stringify({ text: "Internal multimeter continuity fault on J3" }),
      });
      return { startStatus: startRes.status, logStatus: logRes.status };
    }, createdTicketId);

    if (techCheck.startStatus !== 200 || techCheck.logStatus !== 200) {
      throw new Error(`Expected 200 start/worklog, got ${JSON.stringify(techCheck)}`);
    }

    await page.goto(`${BASE_URL}/tickets/${createdTicketId}`);
    await page.waitForSelector("text=Technical Findings & Verified Diagnosis", { timeout: 8000 });
    await page.waitForSelector("text=Technician Service Actions", { timeout: 8000 });
    await page.waitForSelector("text=Internal multimeter continuity fault on J3", { timeout: 8000 });
    console.log("✓ Assigned technician saw technical sections, actions, and internal worklog");

    // Sign in as requester Juan and confirm PR #77 redaction + 403 /diagnosis
    await page.click('button:has-text("Sign Out")');
    await page.waitForSelector("#auth-username");
    await page.fill("#auth-username", "juan.requester");
    await page.fill("#auth-password", "RequesterPass123!");
    await page.click('button[type="submit"]');
    await page.waitForSelector("text=juan.requester", { timeout: 8000 });

    await page.goto(`${BASE_URL}/tickets/${createdTicketId}`);
    await page.waitForSelector("text=Requester Privacy Policy", { timeout: 8000 });
    await page.waitForSelector("text=Technical text withheld per requester privacy policy", { timeout: 8000 });

    const bodyText = await page.locator("main").innerText();
    for (const secretNote of [
      "Internal supervisor triage note",
      "Internal diagnostic bench note",
      "Internal multimeter continuity fault on J3",
    ]) {
      if (bodyText.includes(secretNote)) {
        throw new Error(`Requester view leaked internal technical note: ${secretNote}`);
      }
    }

    const diagStatus = await page.evaluate(async (ticketId) => {
      const res = await fetch(`/api/v1/tickets/${ticketId}/diagnosis`, { credentials: "include" });
      return res.status;
    }, createdTicketId);
    if (diagStatus !== 403) {
      throw new Error(`Expected 403 on requester direct diagnosis read, got ${diagStatus}`);
    }
    console.log("✓ PR #77 requester privacy verified: internal notes hidden, assign/start withheld cleanly, /diagnosis returned 403");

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
