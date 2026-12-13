export type TicketSummaryScope = "company" | "assigned" | "personal";
export type AssetSummaryScope = "company" | "restricted";
export type RmaSummaryScope = "company" | "assigned" | "restricted";

export interface TicketSummarySection {
  scope: TicketSummaryScope;
  total: number;
  open: number;
  assigned: number;
  inProgress: number;
  pending: number;
  resolved: number;
  closed: number;
  unassigned: number | null;
}

export interface AssetSummarySection {
  scope: AssetSummaryScope;
  total: number | null;
  active: number | null;
  inRepair: number | null;
  retired: number | null;
  assignedToCustodian: number | null;
  assignedToTechnician: number | null;
}

export interface RmaSummarySection {
  scope: RmaSummaryScope;
  total: number | null;
  received: number | null;
  assigned: number | null;
  assessing: number | null;
  assessed: number | null;
  released: number | null;
}

export interface OperationalSummary {
  generatedAt: string;
  tickets: TicketSummarySection;
  assets: AssetSummarySection;
  rmaCases: RmaSummarySection;
}
