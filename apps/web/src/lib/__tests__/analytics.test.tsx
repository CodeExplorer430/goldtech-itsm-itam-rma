import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it } from "vitest";
import {
  AnalyticsBundle,
  buildAnalyticsCsv,
  computeOperationalAnalytics,
  escapeCsvCell,
} from "../analytics";
import { AssetView, CaseDto, Ticket } from "../types";
import {
  DonutShareChart,
  HorizontalDistributionChart,
  VolumeTrendChart,
} from "../../routes/Reports/AnalyticsCharts";
import { ExecutiveSummary } from "../../routes/Reports/ExecutiveSummary";

const makeTicket = (overrides: Partial<Ticket> & { id: string }): Ticket => ({
  requesterId: "00000000-0000-0000-0000-000000000001",
  reportedBy: "juan.requester",
  technicianId: null,
  title: `Ticket ${overrides.id}`,
  description: "Description",
  sourceChannel: "Web",
  status: "Open",
  version: 1,
  createdAt: "2026-12-10T10:00:00Z",
  ...overrides,
});

const makeAsset = (overrides: Partial<AssetView> & { id: string }): AssetView => ({
  serviceTag: `GT-AST-${overrides.id}`,
  description: "Workstation",
  specifications: "16GB RAM",
  condition: "Good",
  location: "HQ Floor 2",
  custodianId: null,
  technicianId: null,
  version: 1,
  createdAt: "2026-12-01T08:00:00Z",
  ...overrides,
});

const makeRmaCase = (id: string, number: number, status: CaseDto["case"]["status"], receivedAt: string): CaseDto => ({
  case: {
    id,
    number,
    productId: `prod-${id}`,
    intakeBy: "00000000-0000-0000-0000-000000000010",
    receivedAt,
    status,
    reportedIssue: "Display flicker",
    intakeCondition: "Intact",
    version: 1,
  },
  product: { customerReference: "Retailer-A", model: "GT-POS-200", serialNumber: `SN-${number}` },
  rma: { reference: `GT-RMA-00000${number}` },
});

function makeBundle(): AnalyticsBundle {
  return {
    tickets: [
      makeTicket({ id: "t1", status: "Open", sourceChannel: "Web", department: "Warehouse", createdAt: "2026-12-11T09:00:00Z" }),
      makeTicket({ id: "t2", status: "Assigned", technicianId: "tech-1", sourceChannel: "Phone", department: "Finance", pendingReason: "WaitingForParts", createdAt: "2026-12-10T11:00:00Z" }),
      makeTicket({ id: "t3", status: "InProgress", technicianId: "tech-1", sourceChannel: "WalkIn", department: "Warehouse", pendingReason: "WaitingForVendor", verifiedDiagnosisId: "diag-1", createdAt: "2026-12-09T14:00:00Z" }),
      makeTicket({ id: "t4", status: "Resolved", technicianId: "tech-2", sourceChannel: "Viber", department: "Sales", verifiedDiagnosisId: "diag-2", createdAt: "2026-11-25T10:00:00Z" }),
      makeTicket({ id: "t5", status: "Closed", technicianId: "tech-2", sourceChannel: "VoIP", department: null, verifiedDiagnosisId: "diag-3", createdAt: "2026-10-01T10:00:00Z" }),
    ],
    ticketPages: 1,
    ticketsTruncated: false,
    unassigned: { status: "ok", items: [makeTicket({ id: "t1", status: "Open", createdAt: "2026-12-11T09:00:00Z" })], pagesFetched: 1, truncated: false },
    assets: {
      status: "ok",
      items: [
        makeAsset({ id: "a1", condition: "Serviceable", location: "HQ Floor 2", custodianId: "emp-1" }),
        makeAsset({ id: "a2", condition: "Good", location: "HQ Floor 2", custodianId: "emp-2" }),
        makeAsset({ id: "a3", condition: "Unserviceable", location: "Warehouse Bay 1", custodianId: null }),
      ],
      pagesFetched: 1,
      truncated: false,
    },
    rmaCases: {
      status: "ok",
      items: [
        makeRmaCase("c1", 1, "Received", "2026-12-11T08:00:00Z"),
        makeRmaCase("c2", 2, "Assessing", "2026-11-28T08:00:00Z"),
        makeRmaCase("c3", 3, "Released", "2026-12-08T08:00:00Z"),
      ],
      pagesFetched: 1,
      truncated: false,
    },
    fetchedAt: "2026-12-12T12:00:00Z",
  };
}

describe("Operational analytics engine, CSV export, and SVG charts", () => {
  it("computeOperationalAnalytics aggregates ticket KPIs, channels, pending reasons, equipment health, and RMA stages", () => {
    const result = computeOperationalAnalytics(makeBundle(), "all", null, new Date("2026-12-12T12:00:00Z"));
    expect(result).not.toBeNull();
    expect(result!.totalTickets).toBe(5);
    expect(result!.activeBacklog).toBe(3);
    expect(result!.completedCount).toBe(2);
    expect(result!.resolutionRatePct).toBe(40);
    expect(result!.verifiedDiagnosisCount).toBe(3);
    expect(result!.verifiedDiagnosisPct).toBe(60);
    expect(result!.pendingTicketsCount).toBe(2);
    expect(result!.unassignedCount).toBe(1);
    expect(result!.channelDistribution.map((c) => [c.key, c.count])).toEqual([
      ["Web", 1],
      ["WalkIn", 1],
      ["Phone", 1],
      ["VoIP", 1],
      ["Viber", 1],
    ]);
    expect(result!.pendingReasonDistribution.map((p) => p.label)).toEqual(["Waiting for parts", "Waiting for vendor"]);
    expect(result!.departmentDistribution[0]).toMatchObject({ label: "Warehouse", count: 2 });
    expect(result!.equipmentSummary).toMatchObject({ totalAssets: 3, serviceableCount: 2, serviceableRatePct: 67, assignedCustodyCount: 2 });
    expect(result!.rmaSummary).toMatchObject({ totalCases: 3, activeCases: 2, releasedCases: 1, releaseRatePct: 33 });
  });

  it("computeOperationalAnalytics filters records by 7d and 30d time windows and returns null on primary error", () => {
    const now = new Date("2026-12-12T12:00:00Z");
    const bundle = makeBundle();
    expect(computeOperationalAnalytics(bundle, "all", "Backend unavailable", now)).toBeNull();

    const win7d = computeOperationalAnalytics(bundle, "7d", null, now)!;
    expect(win7d.totalTickets).toBe(3);
    expect(win7d.volumeTrend).toHaveLength(7);
    expect(win7d.rmaSummary?.totalCases).toBe(2);

    const win30d = computeOperationalAnalytics(bundle, "30d", null, now)!;
    expect(win30d.totalTickets).toBe(4);
    expect(win30d.volumeTrend).toHaveLength(10);
    expect(win30d.rmaSummary?.totalCases).toBe(3);
  });

  it("buildAnalyticsCsv neutralizes formula injection prefixes and formats sections cleanly", () => {
    expect(escapeCsvCell("=SUM(A1:A2)")).toBe("'=SUM(A1:A2)");
    expect(escapeCsvCell("  +cmd|' /C calc'!A0")).toBe("'  +cmd|' /C calc'!A0");
    expect(escapeCsvCell("-1+1")).toBe("'-1+1");
    expect(escapeCsvCell("@HYPERLINK(\"http://evil\")")).toBe("\"'@HYPERLINK(\"\"http://evil\"\")\"");
    expect(escapeCsvCell("\t=1+1")).toBe("'\t=1+1");

    const bundle = makeBundle();
    bundle.tickets[0] = makeTicket({ id: "t-inj", department: "=IMPORTXML(\"http://example.com\",\"//a\")", createdAt: "2026-12-11T09:00:00Z" });
    const analytics = computeOperationalAnalytics(bundle, "all", null, new Date("2026-12-12T12:00:00Z"))!;
    const csv = buildAnalyticsCsv(analytics, "all", "2026-12-12T12:00:00Z");

    expect(csv).toContain("Summary KPIs");
    expect(csv).toContain("Support Status Breakdown");
    expect(csv).toContain("Intake Channels");
    expect(csv).toContain("Equipment Conditions");
    expect(csv).toContain("Customer Product RMA Stages");
    expect(csv).toContain("\"'=IMPORTXML(\"\"http://example.com\"\",\"\"//a\"\")\"");
  });

  it("AnalyticsCharts and ExecutiveSummary render accessible SVG visuals with zero inline style attributes", () => {
    const bundle = makeBundle();
    const analytics = computeOperationalAnalytics(bundle, "7d", null, new Date("2026-12-12T12:00:00Z"))!;

    const chartsHtml = renderToStaticMarkup(
      <div>
        <VolumeTrendChart buckets={analytics.volumeTrend} />
        <HorizontalDistributionChart items={analytics.statusDistribution} ariaLabel="Status breakdown" />
        <DonutShareChart
          percentage={analytics.resolutionRatePct}
          primaryLabel="Completed"
          primaryCount={analytics.completedCount}
          secondaryLabel="Backlog"
          secondaryCount={analytics.activeBacklog}
          centerCaption="Done"
          ariaLabel="Completion share"
        />
      </div>
    );

    const pageHtml = renderToStaticMarkup(
      <MemoryRouter initialEntries={["/reports"]}>
        <ExecutiveSummary initialBundle={bundle} />
      </MemoryRouter>
    );

    for (const html of [chartsHtml, pageHtml]) {
      expect(html).toContain("<svg");
      expect(html).toContain('role="img"');
      expect(html).not.toMatch(/\bstyle=/i);
    }

    expect(pageHtml).toContain("Reports &amp; Analytics");
    expect(pageHtml).toContain("Export CSV");
    expect(pageHtml).toContain("Print Report");
    expect(pageHtml).toContain("Prepared by:");
    expect(pageHtml).toContain("<span>Resolved</span>");
  });
});
