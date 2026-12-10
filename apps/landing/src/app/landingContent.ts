import {
  ClipboardCheck,
  FileCheck2,
  KeyRound,
  QrCode,
  ShieldCheck,
  Sparkles,
  Users,
} from "lucide-react";

export const WORKFLOW_STEPS = [
  {
    step: "1",
    title: "Receive and record the request",
    platform: "Web Portal",
    icon: ClipboardCheck,
    detail:
      "Employees submit a request online, or authorized IT staff record a phone, VoIP, Viber or walk-in request on their behalf.",
  },
  {
    step: "2",
    title: "Assign and check pending work",
    platform: "IT Head / supervisor",
    icon: Users,
    detail:
      "The IT Head or authorized supervisor assigns requests. Technicians see their assigned work and can update it without relying on verbal handovers alone.",
  },
  {
    step: "3",
    title: "Record checks and repairs",
    platform: "Windows & Android",
    icon: QrCode,
    detail:
      "Technicians record findings, work done, component changes and product assessments on Windows. Android supports QR equipment lookup and on-site inspections.",
  },
  {
    step: "4",
    title: "Update status and keep records",
    platform: "Reports / handover",
    icon: FileCheck2,
    detail:
      "Keep a record of work and progress, print service reports where needed, and retain existing physical signatures and external approvals.",
  },
] as const;

export const ROLE_MATRIX = [
  {
    role: "Employees / Requesters",
    surface: "Web Service Portal",
    responsibilities: "Submit support requests, track permitted status history, and confirm resolution closure.",
  },
  {
    role: "Authorized IT staff / asset records",
    surface: "Web Service Portal",
    responsibilities: "Register Goldtech-owned equipment, record custody handovers and print QR labels.",
  },
  {
    role: "Product service / RMA staff",
    surface: "Web Service Portal",
    responsibilities: "Record customer or retailer product intake, check assessment status and record authorized returns.",
  },
  {
    role: "IT technicians / authorized field staff",
    surface: "Windows Workbench · Android Field",
    responsibilities: "Record checks, verified findings, repairs, component changes, product assessments and on-site QR inspections.",
  },
  {
    role: "IT Head / authorized supervisors",
    surface: "Web · Windows (Read-Only) · Android",
    responsibilities: "Assign work and review pending requests; authorized staff can also record requests received by phone, walk-in, Viber or VoIP.",
  },
] as const;

export const SECURITY_CONTROLS = [
  {
    icon: KeyRound,
    title: "Authorized access",
    detail:
      "Staff sign in to access the records and actions they are permitted to use. Sessions can be revoked.",
  },
  {
    icon: ShieldCheck,
    title: "Traceable updates",
    detail:
      "The system records who made changes and helps prevent duplicate submissions and conflicting updates.",
  },
  {
    icon: Sparkles,
    title: "Help writing service notes",
    detail:
      "Documentation assistance is available only when enabled and qualified. It helps improve wording, not diagnose or approve work. Staff review suggestions and can always write notes manually.",
  },
] as const;
