import { loginAs, signOut } from "./helpers.mjs";

// -------------------------------------------------------------
// Flow 9: AI Capability Contract, Pre-Send Consent Gate & Fail-Closed Preservation
// -------------------------------------------------------------
export async function runAiCapabilityFlow({ page, baseUrl }) {
  console.log("\n[Test 9] Verify GET /api/v1/ai/capabilities contract, consent gate, and input preservation");
  const [capResp] = await Promise.all([
    page.waitForResponse(
      (res) => res.url().includes("/api/v1/ai/capabilities") && res.request().method() === "GET"
    ),
    page.goto(`${baseUrl}/tickets/new`),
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
}

// -------------------------------------------------------------
// Flow 13: PR #77 Requester Privacy, Technical Hiding & Stale Concurrency
// -------------------------------------------------------------
export async function runRequesterPrivacyFlow({ page, baseUrl, createdTicketId, markTechnicianId }) {
  console.log("\n[Test 13] Verify PR #77 requester privacy, internal worklog filtering, and 412 conflict");
  await signOut(page);
  await loginAs(page, "sarah.supervisor", "SupervisorPass123!");

  const assignCheck = await page.evaluate(async ({ ticketId, techId }) => {
    const csrfRes = await fetch("/api/v1/auth/csrf", { credentials: "include" });
    const csrf = (await csrfRes.json()).token;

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
  await signOut(page);
  await loginAs(page, "mark.technician", "TechnicianPass123!");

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

  await page.goto(`${baseUrl}/tickets/${unassignedTechCheck.ticketId}`);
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

  await page.goto(`${baseUrl}/tickets/${createdTicketId}`);
  await page.waitForSelector("text=Technical Findings & Verified Diagnosis", { timeout: 8000 });
  await page.waitForSelector("text=Technician Service Actions", { timeout: 8000 });
  await page.waitForSelector("text=Internal multimeter continuity fault on J3", { timeout: 8000 });
  console.log("✓ Assigned technician saw technical sections, actions, and internal worklog");

  // Sign in as requester Juan and confirm PR #77 redaction + 403 /diagnosis
  await signOut(page);
  await loginAs(page, "juan.requester", "RequesterPass123!");

  await page.goto(`${baseUrl}/tickets/${createdTicketId}`);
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
}
