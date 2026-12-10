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
    title: "Structured Intake in Web",
    platform: "Web Portal",
    icon: ClipboardCheck,
    detail:
      "Employees submit support tickets, IT administrators register company hardware with server-issued tags, and service staff log external customer RMA equipment separately.",
  },
  {
    step: "2",
    title: "Scoped Assignment & Queue",
    platform: "Supervisor Control",
    icon: Users,
    detail:
      "Supervisors route requests to assigned technicians with optimistic concurrency guards, ensuring only authorized operators see or modify scoped operational records.",
  },
  {
    step: "3",
    title: "Bench Diagnostics & Field QR",
    platform: "Windows & Android",
    icon: QrCode,
    detail:
      "Technicians capture verified diagnoses, component replacements, and RMA assessments on Windows x64, while field technicians scan opaque QR tags and submit inspections on Android.",
  },
  {
    step: "4",
    title: "Printable Sign-Off & Audit Trail",
    platform: "External Accountability",
    icon: FileCheck2,
    detail:
      "Completed tickets and released RMA cases produce printable service records with dedicated physical signature lines while immutable audit entries preserve every state transition.",
  },
] as const;

export const ROLE_MATRIX = [
  {
    role: "Employees / Requesters",
    surface: "Web Service Portal",
    responsibilities: "Submit support requests, track permitted status history, and confirm resolution closure.",
  },
  {
    role: "IT Asset Administrators",
    surface: "Web Service Portal",
    responsibilities: "Register Goldtech-owned hardware, manage custody handovers, and print server-issued QR labels.",
  },
  {
    role: "Service Desk / RMA Staff",
    surface: "Web Service Portal",
    responsibilities: "Log external customer/retailer product intake, track assessment readiness, and record authorized RMA release.",
  },
  {
    role: "Bench & Field Technicians",
    surface: "Windows Workbench · Android Field",
    responsibilities: "Record verified diagnoses, log component replacements, assess RMA equipment, and complete on-site QR inspections.",
  },
  {
    role: "Supervisors",
    surface: "Web · Windows (Read-Only) · Android",
    responsibilities: "Assign queues, coordinate manual intake (phone, walk-in, Viber, VoIP), and review operational summaries.",
  },
] as const;

export const SECURITY_CONTROLS = [
  {
    icon: KeyRound,
    title: "Role-Scoped Sessions & Revocation",
    detail:
      "Browser sessions use HttpOnly, Secure, SameSite=Strict cookies paired with anti-forgery CSRF verification; native Windows and Android clients authenticate via revocable Bearer tokens.",
  },
  {
    icon: ShieldCheck,
    title: "Concurrency & Append-Only Audit",
    detail:
      "State transitions enforce If-Match version checks and idempotency keys inside atomic database transactions, recording immutable operational history without silent overwrites.",
  },
  {
    icon: Sparkles,
    title: "Human-Reviewed Documentation Drafting",
    detail:
      "Optional AI drafting refines narrative wording only when explicitly enabled and qualified; original text stays preserved, manual workflows stay independent, and humans review every edit.",
  },
] as const;
