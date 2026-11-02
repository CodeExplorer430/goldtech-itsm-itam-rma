import type { PersonaId } from "../app/personas";

export type PrototypeUser = {
  username: string;
  displayName: string;
  roleLabel: string;
  personaId: PersonaId;
};

export type PrototypeAccount = PrototypeUser & {
  accessKey: string;
};

export const prototypeAccounts: PrototypeAccount[] = [
  {
    username: "employee.demo",
    accessKey: "employee-demo",
    displayName: "Alex Santos",
    roleLabel: "Employee requester",
    personaId: "employee",
  },
  {
    username: "asset.admin.demo",
    accessKey: "asset-demo",
    displayName: "Morgan Cruz",
    roleLabel: "IT asset administrator",
    personaId: "asset-admin",
  },
  {
    username: "service.intake.demo",
    accessKey: "service-demo",
    displayName: "Taylor Reyes",
    roleLabel: "Product-service intake staff",
    personaId: "product-service",
  },
];
