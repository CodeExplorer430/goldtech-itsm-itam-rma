import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { buttonVariants } from "../components/ui/Button";
import { UserDirectoryPicker } from "../components/common/UserDirectoryPicker";
import { Sidebar } from "../components/layout/Sidebar";
import { TicketList } from "../routes/EmployeePortal/TicketList";
import { TicketCreate } from "../routes/EmployeePortal/TicketCreate";
import { TicketDetail } from "../routes/EmployeePortal/TicketDetail";
import { TicketTechnicalPanel } from "../routes/EmployeePortal/TicketTechnicalPanel";
import { UnassignedQueueView } from "../routes/EmployeePortal/UnassignedQueueView";
import { ExecutiveSummary } from "../routes/Reports/ExecutiveSummary";
import { AssetList } from "../routes/AssetAdmin/AssetList";
import { AssetCreate } from "../routes/AssetAdmin/AssetCreate";
import { RmaList } from "../routes/RmaPortal/RmaList";
import { RmaIntake } from "../routes/RmaPortal/RmaIntake";
import { ManualIntakeForm } from "../routes/ManualIntake/ManualIntakeForm";
import { Diagnosis, Ticket } from "../lib/types";

const defaultAuthState = {
  session: {
    id: "00000000-0000-0000-0000-000000000001",
    username: "sarah.supervisor",
    roles: ["Supervisor", "Technician", "AssetAdmin", "ServiceStaff"],
  },
  isLoading: false,
  login: vi.fn(),
  logout: vi.fn(),
  isSupervisor: true,
  isTechnician: true,
  isRequester: false,
  isAssetAdmin: true,
  isServiceStaff: true,
  isAuthenticated: true,
};

let currentAuthState = defaultAuthState;

vi.mock("../lib/auth-context", () => ({
  useAuth: () => currentAuthState,
}));

afterEach(() => {
  currentAuthState = defaultAuthState;
});

function renderWithRouter(node: React.ReactElement, initialEntry = "/"): string {
  return renderToStaticMarkup(
    <MemoryRouter initialEntries={[initialEntry]}>{node}</MemoryRouter>
  );
}

describe("Web accessibility and rendering invariants", () => {
  it("never nests <button> inside <a> or <a> inside <button> across list and intake views", () => {
    const views: Array<[string, React.ReactElement]> = [
      ["TicketList", <TicketList />],
      ["TicketCreate", <TicketCreate />],
      ["AssetList", <AssetList />],
      ["AssetCreate", <AssetCreate />],
      ["RmaList", <RmaList />],
      ["RmaIntake", <RmaIntake />],
      ["ManualIntakeForm", <ManualIntakeForm />],
    ];

    for (const [name, element] of views) {
      const html = renderWithRouter(element);
      expect(html, `${name} must not nest <button> inside <a>`).not.toMatch(
        /<a\b[^>]*>(?:(?!<\/a>).)*<button\b/s
      );
      expect(html, `${name} must not nest <a> inside <button>`).not.toMatch(
        /<button\b[^>]*>(?:(?!<\/button>).)*<a\b/s
      );
    }
  });

  it("renders Sidebar mobile drawer with dialog role, aria-label, and close button", () => {
    const html = renderWithRouter(<Sidebar isOpen={true} onClose={vi.fn()} />);
    expect(html).toContain('role="dialog"');
    expect(html).toContain('aria-modal="true"');
    expect(html).toContain('aria-label="Navigation menu"');
    expect(html).toContain('aria-label="Close navigation"');
    expect(html).toContain("Support Requests");
    expect(html).toContain("Record Request");
    expect(html).toContain("Company Equipment");
    expect(html).toContain("Customer Product Service");
    expect(html).toContain("Summary");
    expect(html).not.toContain("ITAM");
  });

  it("renders ManualIntakeForm with plain labels, optional details toggle, aria-pressed channels, and consistent focus rings", () => {
    const collapsedHtml = renderWithRouter(<ManualIntakeForm />, "/manual-intake");

    const collapsedLabelFors = Array.from(
      collapsedHtml.matchAll(/<label\b[^>]*\bfor="([^"]+)"/g)
    ).map((match) => match[1]);
    expect(collapsedLabelFors).toEqual([
      "manual-requester-id",
      "manual-ticket-title",
      "manual-ticket-desc",
    ]);
    for (const targetId of collapsedLabelFors) {
      expect(collapsedHtml).toContain(`id="${targetId}"`);
    }

    const totalCollapsedLabels = (collapsedHtml.match(/<label\b/g) || []).length;
    expect(totalCollapsedLabels).toBe(collapsedLabelFors.length);

    // Channel group uses aria-pressed on toggle buttons
    expect(collapsedHtml).toContain('role="group"');
    expect(collapsedHtml).toContain('aria-labelledby="manual-intake-channel-label"');
    expect(collapsedHtml.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(collapsedHtml.match(/aria-pressed="false"/g)).toHaveLength(3);

    // Plain workplace language and duplicate-check banner
    expect(collapsedHtml).toContain("Record Phone or Walk-In Request");
    expect(collapsedHtml).toContain("Problem summary");
    expect(collapsedHtml).toContain("What was reported");
    expect(collapsedHtml).toContain("Check existing requests before recording a duplicate");
    expect(collapsedHtml).toContain("Optional details (equipment, location, department)");
    expect(collapsedHtml).not.toContain("Monolith");
    expect(collapsedHtml).not.toContain("Beneficiary Requester UUID");
    expect(collapsedHtml).not.toContain("Persist Assisted Request");

    // Expanded optional details render associated equipment, location, and department fields
    const expandedHtml = renderWithRouter(
      <ManualIntakeForm initialShowOptionalDetails={true} />,
      "/manual-intake"
    );
    const expandedLabelFors = Array.from(
      expandedHtml.matchAll(/<label\b[^>]*\bfor="([^"]+)"/g)
    ).map((match) => match[1]);
    expect(expandedLabelFors).toEqual([
      "manual-requester-id",
      "manual-ticket-title",
      "manual-ticket-desc",
      "manual-equipment-ref",
      "manual-location",
      "manual-department",
    ]);
    for (const targetId of expandedLabelFors) {
      expect(expandedHtml).toContain(`id="${targetId}"`);
    }

    // Consistent focus-ring utility (no legacy focus:ring-1)
    expect(expandedHtml).toContain("focus:ring-2 focus:ring-focus-ring");
    expect(expandedHtml).not.toContain("focus:ring-1");
  });

  it("renders UserDirectoryPicker with combobox semantics and formatted selected account chip", () => {
    const html = renderToStaticMarkup(
      <UserDirectoryPicker
        id="picker-tech"
        kind="technicians"
        label="Technician"
        value="11111111-1111-1111-1111-111111111111"
        selectedEntry={{
          id: "11111111-1111-1111-1111-111111111111",
          username: "mark.technician",
          displayName: "Mark Reyes",
        }}
        onChange={vi.fn()}
        helperText="Choose an enabled technician."
      />
    );

    expect(html).toContain('for="picker-tech"');
    expect(html).toContain('id="picker-tech"');
    expect(html).toContain('role="combobox"');
    expect(html).toContain('aria-autocomplete="list"');
    expect(html).toContain('aria-controls="picker-tech-listbox"');
    expect(html).toContain("Mark Reyes (mark.technician)");
    expect(html).toContain('aria-label="Clear Technician"');
  });

  it("renders TicketList pagination outside hidden desktop table and exposes staff intake shortcut and unassigned tab", () => {
    const sampleTicket: Ticket = {
      id: "22222222-2222-2222-2222-222222222222",
      requesterId: "00000000-0000-0000-0000-000000000002",
      reportedBy: "juan.requester",
      technicianId: null,
      title: "Receipt printer paper jam",
      description: "Jams every shift",
      sourceChannel: "Phone",
      status: "Open",
      version: 1,
      createdAt: "2026-12-10T00:00:00Z",
    };

    const html = renderWithRouter(
      <TicketList initialTickets={[sampleTicket]} initialNextCursor="cursor-page-2" />
    );

    expect(html).toContain("Record phone / walk-in request");
    expect(html).toContain("Unassigned queue");
    expect(html).toContain("Load Next Page");

    // Ensure Load Next Page appears after the hidden sm:block table wrapper closes
    const desktopWrapperIndex = html.indexOf("hidden sm:block");
    const tableEndIndex = html.indexOf("</table>");
    const paginationIndex = html.indexOf("Load Next Page");
    expect(desktopWrapperIndex).toBeGreaterThan(-1);
    expect(tableEndIndex).toBeGreaterThan(desktopWrapperIndex);
    expect(paginationIndex).toBeGreaterThan(tableEndIndex);
    // Must not sit inside the hidden sm:block container (two closing divs end overflow-x-auto + hidden sm:block)
    const betweenTableAndPagination = html.slice(tableEndIndex, paginationIndex);
    expect(betweenTableAndPagination).toContain("</table></div></div>");
  });

  it("exposes buttonVariants with focus ring and variant styles for Link navigation", () => {
    const primaryClasses = buttonVariants({ variant: "primary", size: "sm", className: "gap-1.5" });
    expect(primaryClasses).toContain("bg-brand-primary");
    expect(primaryClasses).toContain("focus:ring-2");
    expect(primaryClasses).toContain("focus:ring-focus-ring");
    expect(primaryClasses).toContain("gap-1.5");
  });

  it("renders neutral Resolved terminology across TicketList, TicketDetail, ExecutiveSummary, and TicketTechnicalPanel without unconditional Problem Fixed labels", () => {
    const resolvedTicket: Ticket = {
      id: "33333333-3333-3333-3333-333333333333",
      requesterId: "00000000-0000-0000-0000-000000000002",
      reportedBy: "juan.requester",
      technicianId: "00000000-0000-0000-0000-000000000001",
      title: "Barcode scanner disconnects on dock 2",
      description: "Intermittent USB disconnect",
      sourceChannel: "Web",
      status: "Resolved",
      version: 4,
      createdAt: "2026-12-10T00:00:00Z",
    };

    const listHtml = renderWithRouter(<TicketList initialTickets={[resolvedTicket]} />);
    expect(listHtml).toContain('<option value="Resolved">Resolved</option>');
    expect(listHtml).toContain(">Resolved<");
    expect(listHtml).not.toContain("Problem Fixed");

    const summaryHtml = renderWithRouter(<ExecutiveSummary initialTickets={[resolvedTicket]} />, "/reports");
    expect(summaryHtml).toContain("<span>Resolved</span>");
    expect(summaryHtml).not.toContain("Problem Fixed");

    currentAuthState = {
      ...defaultAuthState,
      session: {
        id: resolvedTicket.requesterId,
        username: "juan.requester",
        roles: ["Requester"],
      },
      isSupervisor: false,
      isTechnician: false,
      isRequester: true,
      isAssetAdmin: false,
      isServiceStaff: false,
    };

    const requesterDetailHtml = renderWithRouter(
      <TicketDetail initialTicket={resolvedTicket} />,
      `/tickets/${resolvedTicket.id}`
    );
    expect(requesterDetailHtml).toContain(">Resolved<");
    expect(requesterDetailHtml).toContain("Support Request Resolved");
    expect(requesterDetailHtml).not.toContain("Problem Fixed");
    expect(requesterDetailHtml).not.toContain("Problem Marked as Fixed");

    const inProgressTicket: Ticket = {
      ...resolvedTicket,
      status: "InProgress",
    };
    const techPanelHtml = renderToStaticMarkup(
      <TicketTechnicalPanel
        ticket={inProgressTicket}
        diagnosis={null}
        canReadTechnical={true}
        canOperateTechnical={true}
        isSubmittingAction={false}
        onCommand={vi.fn(async () => true)}
      />
    );
    expect(techPanelHtml).toContain("Resolution Summary (required to resolve request)");
    expect(techPanelHtml).toContain("Resolve Request");
    expect(techPanelHtml).not.toContain("Mark Problem Fixed");
    expect(techPanelHtml).not.toContain("mark problem fixed");
  });

  it("never exposes private technical diagnosis fields or pendingNote to requesters and renders honest legacy labels for authorized staff", () => {
    const privateTicket: Ticket = {
      id: "44444444-4444-4444-4444-444444444444",
      requesterId: "00000000-0000-0000-0000-000000000002",
      reportedBy: "juan.requester",
      technicianId: "00000000-0000-0000-0000-000000000009",
      title: "Workstation reboot loop",
      description: "Restarts after login",
      sourceChannel: "Web",
      status: "InProgress",
      version: 3,
      createdAt: "2026-12-10T00:00:00Z",
      findings: "SECRET_BENCH_FINDINGS_123",
      verifiedDiagnosisId: "55555555-5555-5555-5555-555555555555",
      pendingReason: "WaitingForParts",
      pendingNote: "SECRET_PENDING_NOTE_456",
    };
    const privateDiagnosis: Diagnosis = {
      id: "55555555-5555-5555-5555-555555555555",
      ticketId: privateTicket.id,
      workCycle: 1,
      verifiedBy: "00000000-0000-0000-0000-000000000009",
      text: "SECRET_DIAGNOSIS_TEXT_789",
      evidence: "SECRET_EVIDENCE_000",
      causeStatus: "ConfirmedCause",
      outcomeStatus: "VerifiedResolved",
      at: "2026-12-10T01:00:00Z",
    };

    currentAuthState = {
      ...defaultAuthState,
      session: {
        id: privateTicket.requesterId,
        username: "juan.requester",
        roles: ["Requester"],
      },
      isSupervisor: false,
      isTechnician: false,
      isRequester: true,
      isAssetAdmin: false,
      isServiceStaff: false,
    };

    const requesterHtml = renderWithRouter(
      <TicketDetail initialTicket={privateTicket} initialDiagnosis={privateDiagnosis} />,
      `/tickets/${privateTicket.id}`
    );
    expect(requesterHtml).toContain("Requester Privacy Notice");
    expect(requesterHtml).toContain("Waiting for parts");
    expect(requesterHtml).not.toContain("SECRET_BENCH_FINDINGS_123");
    expect(requesterHtml).not.toContain("SECRET_PENDING_NOTE_456");
    expect(requesterHtml).not.toContain("SECRET_DIAGNOSIS_TEXT_789");
    expect(requesterHtml).not.toContain("SECRET_EVIDENCE_000");
    expect(requesterHtml).not.toContain("Confirmed cause");
    expect(requesterHtml).not.toContain("Problem fixed");

    const legacyDiagnosis: Diagnosis = {
      ...privateDiagnosis,
      causeStatus: "LegacyUnknown",
      outcomeStatus: "LegacyUnknown",
    };
    const staffLegacyHtml = renderToStaticMarkup(
      <TicketTechnicalPanel
        ticket={privateTicket}
        diagnosis={legacyDiagnosis}
        canReadTechnical={true}
        canOperateTechnical={false}
        isSubmittingAction={false}
        onCommand={vi.fn(async () => true)}
      />
    );
    expect(staffLegacyHtml).toContain("Findings &amp; Recorded Outcome");
    expect(staffLegacyHtml).toContain("Recorded Outcome (Legacy)");
    expect(staffLegacyHtml).toContain("Cause: Not recorded (legacy)");
    expect(staffLegacyHtml).toContain("Outcome: Not recorded (legacy)");
    expect(staffLegacyHtml).toContain("text-status-warning");
    expect(staffLegacyHtml).toContain(
      "legacy status unverified; save fresh verification before resolving."
    );
    expect(staffLegacyHtml).not.toContain("Verified ");
    expect(staffLegacyHtml).not.toContain("Verified Outcome");
    expect(staffLegacyHtml).not.toContain("Problem fixed");
    expect(staffLegacyHtml).not.toContain("Confirmed cause");

    const mixedLegacyDiagnosis: Diagnosis = {
      ...privateDiagnosis,
      causeStatus: "ConfirmedCause",
      outcomeStatus: "LegacyUnknown",
    };
    const staffMixedHtml = renderToStaticMarkup(
      <TicketTechnicalPanel
        ticket={privateTicket}
        diagnosis={mixedLegacyDiagnosis}
        canReadTechnical={true}
        canOperateTechnical={false}
        isSubmittingAction={false}
        onCommand={vi.fn(async () => true)}
      />
    );
    expect(staffMixedHtml).toContain("Recorded Outcome (Legacy)");
    expect(staffMixedHtml).toContain("Outcome: Not recorded (legacy)");
    expect(staffMixedHtml).toContain("legacy status unverified; save fresh verification before resolving.");
    expect(staffMixedHtml).not.toContain("Verified ");
    expect(staffMixedHtml).not.toContain("Verified Outcome");

    const staffVerifiedHtml = renderToStaticMarkup(
      <TicketTechnicalPanel
        ticket={privateTicket}
        diagnosis={privateDiagnosis}
        canReadTechnical={true}
        canOperateTechnical={false}
        isSubmittingAction={false}
        onCommand={vi.fn(async () => true)}
      />
    );
    expect(staffVerifiedHtml).toContain("Findings &amp; Verified Outcome");
    expect(staffVerifiedHtml).toContain("Verified Outcome");
    expect(staffVerifiedHtml).toContain("Attempt 1 • Verified ");
    expect(staffVerifiedHtml).toContain("Cause: Confirmed cause");
    expect(staffVerifiedHtml).toContain("Outcome: Problem fixed");
    expect(staffVerifiedHtml).toContain("SECRET_DIAGNOSIS_TEXT_789");
    expect(staffVerifiedHtml).toContain("SECRET_EVIDENCE_000");
  });

  it("renders UnassignedQueueView error alerts cleanly and disables claim controls while claiming", () => {
    const html = renderWithRouter(
      <UnassignedQueueView
        items={[
          {
            id: "66666666-6666-6666-6666-666666666666",
            title: "Scanner cable loose",
            sourceChannel: "Phone",
            status: "Open",
            createdAt: "2026-12-10T00:00:00Z",
            version: 1,
            equipmentReference: "GT-IT-0010",
            location: "Bay 1",
            department: "Logistics",
          },
        ]}
        isLoading={false}
        isTechnician={true}
        isSupervisor={false}
        claimingId="66666666-6666-6666-6666-666666666666"
        searchTerm=""
        errorMessage="This support request is no longer available to claim."
        onClaim={vi.fn()}
      />
    );
    expect(html).toContain('role="alert"');
    expect(html).toContain("This support request is no longer available to claim.");
    expect(html).toContain("disabled");
  });
});
