import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import { ThemeProvider } from "../theme-context";
import { Sidebar } from "../../components/layout/Sidebar";
import { Header } from "../../components/layout/Header";
import { LoginForm } from "../../components/auth/LoginForm";
import { TicketCreate } from "../../routes/EmployeePortal/TicketCreate";

vi.mock("../auth-context", () => ({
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

function renderWrapped(node: React.ReactElement, initialEntry = "/"): string {
  return renderToStaticMarkup(
    <ThemeProvider>
      <MemoryRouter initialEntries={[initialEntry]}>{node}</MemoryRouter>
    </ThemeProvider>
  );
}

describe("Theme, collapsible sidebar, and left-aligned workspace layout", () => {
  it("renders Sidebar expanded (w-60, aria-expanded=true) and collapsed (w-16, aria-expanded=false) with QR Labels", () => {
    const expandedHtml = renderWrapped(
      <Sidebar collapsed={false} onToggleCollapse={vi.fn()} />
    );
    expect(expandedHtml).toContain("w-60");
    expect(expandedHtml).toContain('aria-expanded="true"');
    expect(expandedHtml).toContain('aria-label="Collapse sidebar"');
    expect(expandedHtml).toContain("QR Labels");

    const collapsedHtml = renderWrapped(
      <Sidebar collapsed={true} onToggleCollapse={vi.fn()} />
    );
    expect(collapsedHtml).toContain("w-16");
    expect(collapsedHtml).toContain('aria-expanded="false"');
    expect(collapsedHtml).toContain('aria-label="Expand sidebar"');
    expect(collapsedHtml).toContain("QR Labels");
    expect(collapsedHtml).toContain('title="QR Labels"');
  });

  it("renders theme toggle button in Header and LoginForm", () => {
    const headerHtml = renderWrapped(<Header />);
    expect(headerHtml).toContain('aria-label="Switch to dark mode"');

    const loginHtml = renderWrapped(<LoginForm />);
    expect(loginHtml).toContain('aria-label="Switch to dark mode"');
  });

  it("renders TicketCreate with left-aligned workspace layout without max-w-2xl mx-auto", () => {
    const html = renderWrapped(<TicketCreate />, "/tickets/new");
    expect(html).toContain("w-full");
    expect(html).not.toContain("max-w-2xl mx-auto");
    expect(html).not.toContain("max-w-5xl");
    expect(html).toContain("Requester Context");
    expect(html).toContain("Pre-Send AI Processing Boundary Notice");
  });
});
