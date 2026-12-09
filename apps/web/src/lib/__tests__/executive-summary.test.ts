import { describe, it, expect, vi } from "vitest";
import { computeSummaryMetrics, fetchBoundedTickets } from "../summary";
import { Ticket, TicketPage } from "../types";

function makeTicket(id: string, status: Ticket["status"], sourceChannel: Ticket["sourceChannel"]): Ticket {
  return {
    id,
    requesterId: "00000000-0000-0000-0000-000000000001",
    reportedBy: "juan.requester",
    technicianId: null,
    title: `Ticket ${id}`,
    description: "Description",
    sourceChannel,
    status,
    version: 1,
    createdAt: "2026-12-08T00:00:00Z",
  };
}

describe("ExecutiveSummary helpers", () => {
  it("follows nextCursor across bounded pages and stops at maxPages", async () => {
    const fetcher = vi
      .fn<(url: string) => Promise<{ data: TicketPage }>>()
      .mockResolvedValueOnce({
        data: {
          items: [makeTicket("t1", "Open", "Web")],
          nextCursor: "cursor-2",
        },
      })
      .mockResolvedValueOnce({
        data: {
          items: [makeTicket("t2", "Resolved", "Viber")],
          nextCursor: "cursor-3",
        },
      });

    const result = await fetchBoundedTickets(fetcher, 100, 2);
    expect(fetcher).toHaveBeenNthCalledWith(1, "/api/v1/tickets?limit=100");
    expect(fetcher).toHaveBeenNthCalledWith(2, "/api/v1/tickets?limit=100&cursor=cursor-2");
    expect(result.tickets).toHaveLength(2);
    expect(result.pagesFetched).toBe(2);
    expect(result.truncated).toBe(true);
  });

  it("returns null metrics when errorMessage is active (fail-closed, no fake zeros)", () => {
    const tickets = [
      makeTicket("t1", "Open", "Web"),
      makeTicket("t2", "InProgress", "Phone"),
      makeTicket("t3", "Assigned", "WalkIn"),
      makeTicket("t4", "Resolved", "Viber"),
      makeTicket("t5", "Closed", "VoIP"),
    ];

    expect(
      computeSummaryMetrics([], "Authentication required (HTTP 401). Ticket metrics are unavailable.")
    ).toBeNull();
    expect(
      computeSummaryMetrics(tickets, "Permission denied (HTTP 403). Ticket metrics are unavailable.")
    ).toBeNull();

    const ok = computeSummaryMetrics(tickets, null);
    expect(ok).toEqual({
      open: 1,
      inProgress: 2,
      resolved: 1,
      closed: 1,
      channels: {
        Web: 1,
        Phone: 1,
        Viber: 1,
        WalkIn: 1,
        VoIP: 1,
      },
    });
  });
});
