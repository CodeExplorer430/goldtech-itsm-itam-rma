import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { parseRetryAfterSeconds } from "../api-safety";
import {
  buildSummaryCsv,
  buildSummaryViewModel,
  computeReportsBackoffMs,
  fetchOperationalSummary,
  formatScopeLabel,
  REPORTS_AUTO_REFRESH_INTERVAL_MS,
} from "../operational-summary";
import { AcceptedDraftOrigin, OperationalSummary, Ticket } from "../types";
import { ExecutiveSummary } from "../../routes/Reports/ExecutiveSummary";
import { TicketTechnicalPanel } from "../../routes/EmployeePortal/TicketTechnicalPanel";
import { startAutoRefresh } from "../use-auto-refresh";
import fs from "node:fs";
import path from "node:path";

const originalFetch = globalThis.fetch;

afterEach(() => {
  globalThis.fetch = originalFetch;
  vi.restoreAllMocks();
});

function makeSummary(overrides?: Partial<OperationalSummary>): OperationalSummary {
  return {
    generatedAt: "2026-12-13T00:00:00Z",
    tickets: {
      scope: "company",
      total: 10,
      open: 2,
      assigned: 3,
      inProgress: 1,
      pending: 2,
      resolved: 3,
      closed: 1,
      unassigned: 2,
    },
    assets: {
      scope: "company",
      total: 15,
      active: 12,
      inRepair: 2,
      retired: 1,
      assignedToCustodian: 10,
      assignedToTechnician: 4,
    },
    rmaCases: {
      scope: "company",
      total: 5,
      received: 1,
      assigned: 1,
      assessing: 1,
      assessed: 1,
      released: 1,
    },
    ...overrides,
  };
}

describe("Web Client Workflow Correctness (F-04, F-23, F-28, F-29, F-30)", () => {
  it("F-04: fetchOperationalSummary executes exactly 1 HTTP request and honors Retry-After backoff", async () => {
    const expected = makeSummary();
    const fetchMock = vi.fn<typeof fetch>().mockResolvedValueOnce(
      new Response(JSON.stringify(expected), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
    );
    globalThis.fetch = fetchMock;

    const controller = new AbortController();
    const result = await fetchOperationalSummary(controller.signal);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(String(fetchMock.mock.calls[0]?.[0])).toBe("/api/v1/reports/operational-summary");
    expect(result).toEqual(expected);

    expect(parseRetryAfterSeconds("45")).toBe(45);
    expect(parseRetryAfterSeconds("0")).toBeUndefined();
    expect(parseRetryAfterSeconds("invalid")).toBeUndefined();

    expect(computeReportsBackoffMs(1)).toBe(30_000);
    expect(computeReportsBackoffMs(2)).toBe(60_000);
    expect(computeReportsBackoffMs(6)).toBe(300_000);
    expect(computeReportsBackoffMs(1, 90)).toBe(90_000);
    expect(computeReportsBackoffMs(1, 600)).toBe(600_000);
    expect(computeReportsBackoffMs(6, 9999)).toBe(3_600_000);
    expect(REPORTS_AUTO_REFRESH_INTERVAL_MS).toBeGreaterThanOrEqual(300_000);

    const execSrc = fs.readFileSync(
      path.resolve(__dirname, "../../routes/Reports/ExecutiveSummary.tsx"),
      "utf8"
    );
    expect(execSrc).toContain("if (controller.signal.aborted || abortControllerRef.current !== controller) return;");
    expect(execSrc).not.toContain("isAbortError(err)");
  });

  it("F-04: startAutoRefresh with refreshOnVisible=false ignores tab-visibility resumes", () => {
    let visibilityListener: (() => void) | undefined;
    const onRefresh = vi.fn();
    const dispose = startAutoRefresh(
      onRefresh,
      { intervalMs: 300_000, enabled: true, refreshOnVisible: false },
      {
        setInterval: () => 1,
        clearInterval: () => {},
        now: () => 100_000,
        document: {
          visibilityState: "visible",
          addEventListener: (_evt: string, fn: EventListenerOrEventListenerObject) => {
            visibilityListener = fn as () => void;
          },
          removeEventListener: () => {},
        },
      }
    );

    visibilityListener?.();
    expect(onRefresh).not.toHaveBeenCalled();
    dispose();
  });

  it("F-23: ExecutiveSummary renders restricted/personal/assigned scopes honestly without fake zeros or inline styles", () => {
    const requesterSummary = makeSummary({
      tickets: {
        scope: "personal",
        total: 0,
        open: 0,
        assigned: 0,
        inProgress: 0,
        pending: 0,
        resolved: 0,
        closed: 0,
        unassigned: null,
      },
      assets: {
        scope: "restricted",
        total: null,
        active: null,
        inRepair: null,
        retired: null,
        assignedToCustodian: null,
        assignedToTechnician: null,
      },
      rmaCases: {
        scope: "restricted",
        total: null,
        received: null,
        assigned: null,
        assessing: null,
        assessed: null,
        released: null,
      },
    });

    const vm = buildSummaryViewModel(requesterSummary);
    expect(vm.assets).toBeNull();
    expect(vm.rmaCases).toBeNull();
    expect(vm.unassignedCount).toBeNull();
    expect(formatScopeLabel("personal")).toBe("Personal scope");
    expect(formatScopeLabel("assigned")).toBe("Assigned scope");
    expect(formatScopeLabel("restricted")).toBe("Staff only");

    const html = renderToStaticMarkup(
      <MemoryRouter initialEntries={["/reports"]}>
        <ExecutiveSummary initialSummary={requesterSummary} />
      </MemoryRouter>
    );

    expect(html).toContain("Personal scope");
    expect(html).toContain("Staff only");
    expect(html).toContain("Restricted to Asset Admins and Supervisors");
    expect(html).toContain("Restricted to Service Staff, Supervisors, and assigned Technicians");
    expect(html).not.toMatch(/\bstyle=/i);

    const csv = buildSummaryCsv(requesterSummary);
    expect(csv).toContain("Company Equipment,Staff only,Restricted,Restricted");
    expect(csv).toContain("Customer RMA,Staff only,Restricted,Restricted");
  });

  it("F-28: ManualIntakeForm uses synchronous isSubmittingRef and pendingKeyRef guards against duplicate submits", () => {
    const source = fs.readFileSync(
      path.resolve(__dirname, "../../routes/ManualIntake/ManualIntakeForm.tsx"),
      "utf8"
    );
    expect(source).toContain("pendingKeyRef = useRef<PendingCommandKeyState | null>(null)");
    expect(source).toContain("isSubmittingRef = useRef(false)");
    expect(source).toContain("if (isSubmittingRef.current) return;");
    expect(source).not.toContain("useState<PendingCommandKeyState | null>");
  });

  it("F-29 & F-30: TicketTechnicalPanel is strictly read-only on Web and shows draft origins only to authorized staff", () => {
    const ticket: Ticket = {
      id: "11111111-1111-1111-1111-111111111111",
      requesterId: "22222222-2222-2222-2222-222222222222",
      reportedBy: "juan.requester",
      technicianId: "33333333-3333-3333-3333-333333333333",
      title: "Workstation NIC drops",
      description: "Ethernet link resets intermittently",
      sourceChannel: "Web",
      status: "InProgress",
      version: 2,
      createdAt: "2026-12-12T08:00:00Z",
    };
    const origins: AcceptedDraftOrigin[] = [
      {
        id: "44444444-4444-4444-4444-444444444444",
        ticketId: ticket.id,
        actorId: ticket.technicianId!,
        operation: "worklog",
        sourceText: "SECRET_DRAFT_RAW_INPUT",
        acceptedText: "SECRET_DRAFT_ACCEPTED_TEXT",
        acceptedTicketVersion: 2,
        at: "2026-12-12T09:00:00Z",
      },
    ];

    const staffHtml = renderToStaticMarkup(
      <TicketTechnicalPanel
        ticket={ticket}
        diagnosis={null}
        draftOrigins={origins}
        canReadTechnical={true}
        canOperateTechnical={true}
      />
    );
    expect(staffHtml).toContain("Read-only on Web");
    expect(staffHtml).toContain("Use Desktop Workbench for Technical Actions");
    expect(staffHtml).toContain("Accepted AI Draft Provenance (1)");
    expect(staffHtml).toContain("SECRET_DRAFT_RAW_INPUT");
    expect(staffHtml).not.toContain("Start Work");
    expect(staffHtml).not.toContain("Save Note");
    expect(staffHtml).not.toContain("Resolve Request");

    const requesterHtml = renderToStaticMarkup(
      <TicketTechnicalPanel
        ticket={ticket}
        diagnosis={null}
        draftOrigins={origins}
        canReadTechnical={false}
        canOperateTechnical={false}
      />
    );
    expect(requesterHtml).toContain("Requester Privacy Notice");
    expect(requesterHtml).not.toContain("Accepted AI Draft Provenance");
    expect(requesterHtml).not.toContain("SECRET_DRAFT_RAW_INPUT");
    expect(requesterHtml).not.toContain("SECRET_DRAFT_ACCEPTED_TEXT");
  });
});
