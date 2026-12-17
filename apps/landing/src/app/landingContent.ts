import {
  Boxes,
  ClipboardCheck,
  ClipboardList,
  FileCheck2,
  KeyRound,
  LifeBuoy,
  PackageCheck,
  QrCode,
  ShieldCheck,
  Sparkles,
  Users,
} from "lucide-react";

export const NAV_LINKS = [
  { href: "#system", label: "System" },
  { href: "#apps", label: "Applications" },
  { href: "#workflow", label: "Workflow" },
  { href: "#roles", label: "Roles" },
  { href: "#security", label: "Safeguards" },
] as const;

export const DEMO_DISCLAIMER =
  "Student project demonstration developed for Goldtech International Distributors, Inc. All demonstration records are fictional.";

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

export const RECORD_BOUNDARIES = [
  {
    icon: LifeBuoy,
    title: "Employee Support",
    detail: "Record computer problems, monitor progress and retain support history.",
  },
  {
    icon: Boxes,
    title: "Internal IT Equipment",
    detail:
      "Register company-owned equipment, issue service tags and QR labels, and maintain repair, custody and component records.",
  },
  {
    icon: PackageCheck,
    title: "Customer Product Servicing",
    detail:
      "Maintain separate records of customer and retailer products received for assessment, repair or return.",
  },
] as const;

export const ROLE_MATRIX = [
  {
    role: "Employees / Requesters",
    surface: "Web Service Portal",
    responsibilities:
      "Submit support requests, check permitted status history, confirm resolution, complete self-service password changes and sign out of active sessions.",
  },
  {
    role: "Authorized IT staff / equipment records",
    surface: "Web Service Portal",
    responsibilities:
      "Register Goldtech-owned equipment, record custody handovers and print QR labels.",
  },
  {
    role: "Product service / RMA staff",
    surface: "Web Service Portal",
    responsibilities:
      "Record customer or retailer product intake, check assessment status and record authorized returns.",
  },
  {
    role: "IT technicians / authorized field staff",
    surface: "Windows Workbench · Goldtech Field (Android)",
    responsibilities:
      "Record checks, verified findings, repairs, component changes, product assessments and on-site QR inspections.",
  },
  {
    role: "IT Head / authorized supervisors",
    surface: "Web · Windows (Read-Only) · Goldtech Field (Android)",
    responsibilities:
      "Assign work and review pending requests; authorized staff can also record requests received by phone, walk-in, Viber or VoIP.",
  },
  {
    role: "Authorized account administrators",
    surface: "Web Service Portal",
    responsibilities:
      "Handle employee onboarding and offboarding, issue one-time account activation and administrator-assisted password recovery codes, unlock or disable accounts, and revoke active sessions under protected account administration safeguards.",
  },
] as const;

export const SECURITY_CONTROLS = [
  {
    icon: KeyRound,
    title: "Authorized access & account lifecycle",
    detail:
      "Staff sign in to access only permitted records and actions. New accounts use one-time account activation, employees can complete self-service password changes, and authorized administrators manage administrator-assisted password recovery, employee onboarding and offboarding, and session revocation under protected account administration rules.",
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
      "When enabled and qualified, documentation assistance helps improve the wording of support requests and technical notes. IT staff review every suggestion. The system does not automatically diagnose equipment, approve repairs or change service records.",
  },
  {
    icon: ClipboardList,
    title: "Built around existing work",
    detail:
      "Employees can continue asking for assistance through familiar communication channels. Existing purchasing procedures, required approvals and physical signatures remain unchanged. The system helps keep track of what was reported, what was done and what remains pending.",
  },
] as const;
