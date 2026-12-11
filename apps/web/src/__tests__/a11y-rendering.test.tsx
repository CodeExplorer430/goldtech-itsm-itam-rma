import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import { buttonVariants } from "../components/ui/Button";
import { UserDirectoryPicker } from "../components/common/UserDirectoryPicker";
import { Sidebar } from "../components/layout/Sidebar";
import { TicketList } from "../routes/EmployeePortal/TicketList";
import { TicketCreate } from "../routes/EmployeePortal/TicketCreate";
import { AssetList } from "../routes/AssetAdmin/AssetList";
import { AssetCreate } from "../routes/AssetAdmin/AssetCreate";
import { RmaList } from "../routes/RmaPortal/RmaList";
import { RmaIntake } from "../routes/RmaPortal/RmaIntake";
import { ManualIntakeForm } from "../routes/ManualIntake/ManualIntakeForm";
import { Ticket } from "../lib/types";

vi.mock("../lib/auth-context", () => ({
  useAuth: () => ({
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
  }),
}));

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
});
