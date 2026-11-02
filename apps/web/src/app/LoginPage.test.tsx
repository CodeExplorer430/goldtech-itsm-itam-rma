import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { describe, expect, it } from "vitest";
import { AuthProvider } from "../auth/AuthContext";
import { LoginPage } from "./LoginPage";

function renderLogin() {
  return render(
    <AuthProvider>
      <MemoryRouter initialEntries={["/login"]}>
        <Routes>
          <Route path="login" element={<LoginPage />} />
          <Route path="support" element={<p>Employee workspace</p>} />
        </Routes>
      </MemoryRouter>
    </AuthProvider>,
  );
}

describe("LoginPage", () => {
  it("keeps prototype account details off the login surface", async () => {
    const user = userEvent.setup();
    renderLogin();

    const accessKey = screen.getByLabelText("Access key");
    expect(screen.queryByText("employee.demo")).not.toBeInTheDocument();
    expect(screen.queryByText("employee-demo")).not.toBeInTheDocument();
    expect(accessKey).toHaveAttribute("type", "password");

    await user.click(screen.getByRole("button", { name: "Show access key" }));
    expect(accessKey).toHaveAttribute("type", "text");
  });

  it("rejects invalid prototype credentials with an accessible error", async () => {
    const user = userEvent.setup();
    renderLogin();

    await user.type(screen.getByLabelText("Username"), "unknown.demo");
    await user.type(screen.getByLabelText("Access key"), "incorrect");
    await user.click(screen.getByRole("button", { name: "Sign in" }));

    expect(screen.getByRole("alert")).toHaveTextContent(/couldn't sign you in/i);
  });

  it("signs in with the employee prototype account", async () => {
    const user = userEvent.setup();
    renderLogin();

    await user.type(screen.getByLabelText("Username"), "employee.demo");
    await user.type(screen.getByLabelText("Access key"), "employee-demo");
    await user.click(screen.getByRole("button", { name: "Sign in" }));

    expect(screen.getByText("Employee workspace")).toBeInTheDocument();
  });
});
