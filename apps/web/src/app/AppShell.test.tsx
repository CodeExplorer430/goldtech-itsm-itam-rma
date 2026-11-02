import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { describe, expect, it } from "vitest";
import { AuthProvider } from "../auth/AuthContext";
import type { PrototypeUser } from "../auth/prototypeAccounts";
import { AppShell } from "./AppShell";

const employee: PrototypeUser = {
  username: "employee.demo",
  displayName: "Alex Santos",
  roleLabel: "Employee requester",
  personaId: "employee",
};

function renderShell(initialUser: PrototypeUser = employee, initialEntry = "/support") {
  return render(
    <AuthProvider initialUser={initialUser}>
      <MemoryRouter initialEntries={[initialEntry]}>
        <Routes>
          <Route element={<AppShell />}>
            <Route path="*" element={<p>Route content</p>} />
          </Route>
          <Route path="login" element={<p>Login route</p>} />
        </Routes>
      </MemoryRouter>
    </AuthProvider>,
  );
}

describe("AppShell", () => {
  it("shows employee navigation and explains the prototype authorization boundary", () => {
    renderShell();

    expect(screen.getAllByText("Alex Santos").length).toBeGreaterThan(0);
    expect(screen.getByText(/API must enforce identity and permissions/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "My Support" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Asset Registry" })).not.toBeInTheDocument();
  });

  it("shows internal asset navigation without mixing RMA actions", () => {
    renderShell({
      username: "asset.admin.demo",
      displayName: "Morgan Cruz",
      roleLabel: "IT asset administrator",
      personaId: "asset-admin",
    }, "/assets");

    expect(screen.getByRole("link", { name: "Asset Registry" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Register Asset" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Product / RMA Intake" })).not.toBeInTheDocument();
  });
});
