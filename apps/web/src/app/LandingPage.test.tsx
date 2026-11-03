import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it } from "vitest";
import { AuthProvider } from "../auth/AuthContext";
import { ThemeProvider } from "../theme/ThemeContext";
import { LandingPage } from "./LandingPage";

describe("LandingPage", () => {
  it("routes visitors to login and keeps release downloads disabled", () => {
    render(<ThemeProvider><AuthProvider><MemoryRouter><LandingPage /></MemoryRouter></AuthProvider></ThemeProvider>);

    expect(screen.getByRole("heading", { name: /service work, one accountable record/i })).toBeInTheDocument();
    expect(screen.getAllByRole("link", { name: /sign in to web portal/i })[0]).toHaveAttribute("href", "/login");

    for (const format of ["APK", "MSI", "EXE"]) {
      expect(screen.getByRole("button", { name: `Download ${format}` })).toBeDisabled();
    }
  });
});
