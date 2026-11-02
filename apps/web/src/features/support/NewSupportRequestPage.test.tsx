import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it } from "vitest";
import { NewSupportRequestPage } from "./NewSupportRequestPage";

function renderPage() {
  return render(<MemoryRouter><NewSupportRequestPage /></MemoryRouter>);
}

describe("NewSupportRequestPage", () => {
  it("keeps ordinary submission available and reports accessible validation errors", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.clear(screen.getByLabelText("What happened?"));
    await user.click(screen.getByRole("button", { name: "Submit support request" }));

    expect(screen.getByText(/enter a short subject/i)).toHaveAttribute("role", "alert");
    expect(screen.getByText(/choose the category/i)).toHaveAttribute("role", "alert");
    expect(screen.getByText(/at least 20 characters/i)).toHaveAttribute("role", "alert");
  });

  it("requires explicit review before applying an AI wording suggestion", async () => {
    const user = userEvent.setup();
    renderPage();

    const description = screen.getByLabelText("What happened?");
    await user.click(screen.getByRole("button", { name: "Improve wording" }));

    expect(screen.getByText(/does not diagnose the issue, save, or submit/i)).toBeInTheDocument();
    expect(description).toHaveValue("PC powers on, no display; restarted once");

    await user.click(screen.getByRole("button", { name: "Use suggestion" }));
    expect(description).toHaveValue("The workstation powers on, but the monitor displays no image. The employee restarted it once; the issue remains.");
  });
});
