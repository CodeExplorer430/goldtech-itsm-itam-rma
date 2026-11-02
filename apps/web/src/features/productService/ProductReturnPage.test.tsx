import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { describe, expect, it } from "vitest";
import { ProductReturnPage } from "./ProductReturnPage";

describe("ProductReturnPage", () => {
  it("keeps technical findings read-only and physical authorization external", () => {
    render(
      <MemoryRouter initialEntries={["/product-service/RMA-2026-0014/return"]}>
        <Routes><Route path="product-service/:caseId/return" element={<ProductReturnPage />} /></Routes>
      </MemoryRouter>,
    );

    expect(screen.getByText(/read-only in the web portal/i)).toBeInTheDocument();
    expect(screen.getByText(/does not approve the release/i)).toBeInTheDocument();
    expect(screen.getAllByText(/physical receiving signature/i)).toHaveLength(2);
    expect(screen.queryByRole("textbox", { name: /technical assessment/i })).not.toBeInTheDocument();
  });
});
