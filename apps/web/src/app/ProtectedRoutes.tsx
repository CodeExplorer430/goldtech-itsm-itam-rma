import type { ReactNode } from "react";
import { Navigate, Outlet } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { StatePanel } from "../components/StatePanel";
import type { PersonaId } from "./personas";

export function RequireAuth() {
  const { user } = useAuth();
  return user ? <Outlet /> : <Navigate replace to="/login" />;
}

export function RequirePersona({ persona, children }: { persona: PersonaId; children: ReactNode }) {
  const { user } = useAuth();
  if (!user) return <Navigate replace to="/login" />;
  if (user.personaId === persona) return children;
  return (
    <StatePanel
      kind="unauthorized"
      title="This workspace is not available"
      description="The prototype account cannot present this section. This screen does not reveal record details, and the production API must enforce authorization independently."
    />
  );
}
