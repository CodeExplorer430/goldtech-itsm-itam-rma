import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it } from "vitest";
import { AssetRegistryPage } from "./AssetRegistryPage";

describe("AssetRegistryPage", () => {
  it("identifies the registry as company-owned and omits external product records", () => {
    render(<MemoryRouter><AssetRegistryPage /></MemoryRouter>);

    expect(screen.getByText(/Goldtech-owned equipment/i)).toBeInTheDocument();
    expect(screen.getByText("GT-IT-0027")).toBeInTheDocument();
    expect(screen.queryByText("RMA-2026-0014")).not.toBeInTheDocument();
    expect(screen.queryByText("Sample Retailer")).not.toBeInTheDocument();
  });
});
