export type TicketStatus = "Assigned" | "Awaiting requester" | "Resolved";

export type SupportTicket = {
  id: string;
  title: string;
  category: string;
  status: TicketStatus;
  priority: "Normal";
  submittedAt: string;
  affectedAsset?: string;
  originalDescription: string;
  updates: Array<{ title: string; detail: string; at: string; complete: boolean }>;
  attachments: string[];
};

export const supportTickets: SupportTicket[] = [
  {
    id: "TCK-2026-0042",
    title: "Workstation powers on but no display",
    category: "Hardware",
    status: "Assigned",
    priority: "Normal",
    submittedAt: "Mar 28, 2026 · 9:15 AM",
    affectedAsset: "GT-IT-0027 · Dell OptiPlex 7090",
    originalDescription: "PC powers on, no display; restarted once",
    updates: [
      { title: "Request submitted", detail: "The original report was recorded from the web portal.", at: "Mar 28 · 9:15 AM", complete: true },
      { title: "Assigned to support", detail: "The responsible team is reviewing the request.", at: "Mar 28 · 10:30 AM", complete: true },
      { title: "Technical assessment", detail: "Work continues in the technician workbench. Requester-visible updates will appear here.", at: "Current status", complete: false },
    ],
    attachments: ["monitor-status.jpg"],
  },
  {
    id: "TCK-2026-0038",
    title: "Remote connection drops intermittently",
    category: "Network access",
    status: "Awaiting requester",
    priority: "Normal",
    submittedAt: "Mar 25, 2026 · 2:40 PM",
    originalDescription: "Remote connection disconnects during longer sessions.",
    updates: [],
    attachments: [],
  },
  {
    id: "TCK-2026-0019",
    title: "Mailbox access request",
    category: "Software access",
    status: "Resolved",
    priority: "Normal",
    submittedAt: "Mar 14, 2026 · 11:05 AM",
    originalDescription: "Access to the assigned mailbox is unavailable.",
    updates: [],
    attachments: [],
  },
];

export type InternalAsset = {
  id: string;
  manufacturer: string;
  model: string;
  equipmentType: string;
  custodian: string;
  department: string;
  location: string;
  condition: "Operational" | "Diagnostic hold" | "Maintenance";
  serviceReference: string;
};

export const internalAssets: InternalAsset[] = [
  {
    id: "GT-IT-0027",
    manufacturer: "Dell",
    model: "OptiPlex 7090",
    equipmentType: "Desktop workstation",
    custodian: "Alex Santos",
    department: "Enterprise Logistics",
    location: "Sample Office · Floor 2",
    condition: "Diagnostic hold",
    serviceReference: "TCK-2026-0042",
  },
  {
    id: "GT-IT-0012",
    manufacturer: "Lenovo",
    model: "ThinkPad L14 Gen 3",
    equipmentType: "Mobile workstation",
    custodian: "Jamie Reyes",
    department: "Field Operations",
    location: "Remote assignment",
    condition: "Operational",
    serviceReference: "—",
  },
  {
    id: "GT-IT-0044",
    manufacturer: "Dell",
    model: "UltraSharp U2723QE",
    equipmentType: "Monitor",
    custodian: "Alex Santos",
    department: "Enterprise Logistics",
    location: "Sample Office · Floor 2",
    condition: "Operational",
    serviceReference: "—",
  },
];

export const sampleAsset = internalAssets[0];

export const assetHistory = {
  components: [
    { name: "512 GB SSD", reference: "SSD-EXAMPLE-014", state: "Installed" },
    { name: "32 GB memory", reference: "Component reference withheld", state: "Installed" },
  ],
  custody: [
    { title: "Assigned to Alex Santos", detail: "Sample Office · Floor 2", at: "Jan 15, 2024" },
    { title: "Registered as a Goldtech-owned asset", detail: "Initial custody record", at: "Jan 14, 2024" },
  ],
  maintenance: [
    { title: "Diagnostic hold recorded", detail: "Linked request TCK-2026-0042", at: "Mar 28, 2026" },
    { title: "Routine inspection recorded", detail: "No technical details exposed in the web portal", at: "Nov 18, 2025" },
  ],
};

export const sampleRma = {
  id: "RMA-2026-0014",
  source: "Sample Retailer",
  product: "Wireless keyboard",
  serial: "DEMO-SERIAL-001",
  reportedFault: "A key sometimes repeats during normal use.",
  receivedDate: "Mar 26, 2026",
  receivingStaff: "Taylor Reyes",
  state: "Ready for return",
  technicalAssessment: "The technician assessment is complete. The detailed work record remains in the WPF workbench.",
  disposition: "Return to retailer",
  timeline: [
    { title: "Intake recorded", detail: "External ownership confirmed", complete: true },
    { title: "Assessment completed in WPF", detail: "Read-only result received", complete: true },
    { title: "Ready for return", detail: "Awaiting permitted release record", complete: false },
    { title: "Return recorded", detail: "Not yet recorded", complete: false },
  ],
};

export const aiDraft = {
  original: "PC powers on, no display; restarted once",
  suggestion: "The workstation powers on, but the monitor displays no image. The employee restarted it once; the issue remains.",
};
