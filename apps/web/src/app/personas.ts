import type { LucideIcon } from "lucide-react";
import { Boxes, ClipboardPlus, FileClock, LifeBuoy, PackageCheck, PackagePlus, PlusCircle, Search } from "lucide-react";

export type PersonaId = "employee" | "asset-admin" | "product-service";

export type NavigationItem = {
  label: string;
  to: string;
  icon: LucideIcon;
  end?: boolean;
};

export type Persona = {
  id: PersonaId;
  label: string;
  shortLabel: string;
  description: string;
  defaultPath: string;
  navigation: NavigationItem[];
};

export const personas: Persona[] = [
  {
    id: "employee",
    label: "Employee requester",
    shortLabel: "Employee",
    description: "Personal support intake and status",
    defaultPath: "/support",
    navigation: [
      { label: "My Support", to: "/support", icon: LifeBuoy, end: true },
      { label: "New Support Request", to: "/support/new", icon: PlusCircle },
      { label: "Sample Ticket", to: "/support/TCK-2026-0042", icon: FileClock },
    ],
  },
  {
    id: "asset-admin",
    label: "IT asset administrator",
    shortLabel: "IT assets",
    description: "Goldtech-owned asset administration",
    defaultPath: "/assets",
    navigation: [
      { label: "Asset Registry", to: "/assets", icon: Search, end: true },
      { label: "Register Asset", to: "/assets/new", icon: ClipboardPlus },
      { label: "Sample Asset", to: "/assets/GT-IT-0027", icon: Boxes },
    ],
  },
  {
    id: "product-service",
    label: "Product-service intake staff",
    shortLabel: "Product service",
    description: "External product intake and return",
    defaultPath: "/product-service/new",
    navigation: [
      { label: "Product / RMA Intake", to: "/product-service/new", icon: PackagePlus },
      { label: "Return Record", to: "/product-service/RMA-2026-0014/return", icon: PackageCheck },
    ],
  },
];

export function personaForPath(pathname: string): PersonaId {
  if (pathname.startsWith("/assets")) return "asset-admin";
  if (pathname.startsWith("/product-service")) return "product-service";
  return "employee";
}
