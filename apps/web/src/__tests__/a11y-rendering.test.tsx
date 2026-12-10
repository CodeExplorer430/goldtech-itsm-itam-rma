import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import { buttonVariants } from "../components/ui/Button";
import { Sidebar } from "../components/layout/Sidebar";
import { TicketList } from "../routes/EmployeePortal/TicketList";
import { TicketCreate } from "../routes/EmployeePortal/TicketCreate";
import { AssetList } from "../routes/AssetAdmin/AssetList";
import { AssetCreate } from "../routes/AssetAdmin/AssetCreate";
import { RmaList } from "../routes/RmaPortal/RmaList";
import { RmaIntake } from "../routes/RmaPortal/RmaIntake";
import { ManualIntakeForm } from "../routes/ManualIntake/ManualIntakeForm";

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
  });

  it("renders ManualIntakeForm with associated labels, aria-pressed channel buttons, and consistent focus rings", () => {
    const html = renderWithRouter(<ManualIntakeForm />, "/manual-intake");

    // Every <label> must have a for attribute whose target id exists in the markup
    const labelFors = Array.from(html.matchAll(/<label\b[^>]*\bfor="([^"]+)"/g)).map(
      (match) => match[1]
    );
    expect(labelFors).toEqual([
      "manual-requester-id",
      "manual-ticket-title",
      "manual-ticket-desc",
    ]);
    for (const targetId of labelFors) {
      expect(html).toContain(`id="${targetId}"`);
    }

    const totalLabels = (html.match(/<label\b/g) || []).length;
    expect(totalLabels).toBe(labelFors.length);

    // Channel group uses aria-pressed on toggle buttons
    expect(html).toContain('role="group"');
    expect(html).toContain('aria-labelledby="manual-intake-channel-label"');
    expect(html.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(html.match(/aria-pressed="false"/g)).toHaveLength(3);

    // Consistent focus-ring utility (no legacy focus:ring-1)
    expect(html).toContain("focus:ring-2 focus:ring-focus-ring");
    expect(html).not.toContain("focus:ring-1");
  });

  it("exposes buttonVariants with focus ring and variant styles for Link navigation", () => {
    const primaryClasses = buttonVariants({ variant: "primary", size: "sm", className: "gap-1.5" });
    expect(primaryClasses).toContain("bg-brand-primary");
    expect(primaryClasses).toContain("focus:ring-2");
    expect(primaryClasses).toContain("focus:ring-focus-ring");
    expect(primaryClasses).toContain("gap-1.5");
  });
});
