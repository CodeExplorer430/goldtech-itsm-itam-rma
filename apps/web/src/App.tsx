import type { ReactNode } from "react";
import { BrowserRouter, Navigate, Route, Routes } from "react-router-dom";
import { AppShell } from "./app/AppShell";
import { FoundationHome } from "./app/FoundationHome";
import { LandingPage } from "./app/LandingPage";
import { LoginPage } from "./app/LoginPage";
import { RequireAuth, RequirePersona } from "./app/ProtectedRoutes";
import type { PersonaId } from "./app/personas";
import { AuthProvider } from "./auth/AuthContext";
import { AssetDetailsPage } from "./features/assets/AssetDetailsPage";
import { AssetRegistryPage } from "./features/assets/AssetRegistryPage";
import { RegisterAssetPage } from "./features/assets/RegisterAssetPage";
import { ProductIntakePage } from "./features/productService/ProductIntakePage";
import { ProductReturnPage } from "./features/productService/ProductReturnPage";
import { NewSupportRequestPage } from "./features/support/NewSupportRequestPage";
import { SupportListPage } from "./features/support/SupportListPage";
import { TicketDetailsPage } from "./features/support/TicketDetailsPage";

function protectedScreen(persona: PersonaId, screen: ReactNode) {
  return <RequirePersona persona={persona}>{screen}</RequirePersona>;
}

export default function App() {
  return (
    <AuthProvider>
      <BrowserRouter>
        <Routes>
          <Route index element={<LandingPage />} />
          <Route path="login" element={<LoginPage />} />
          <Route element={<RequireAuth />}>
            <Route element={<AppShell />}>
              <Route path="workspace" element={<FoundationHome />} />
              <Route
                path="support"
                element={protectedScreen("employee", <SupportListPage />)}
              />
              <Route
                path="support/new"
                element={protectedScreen("employee", <NewSupportRequestPage />)}
              />
              <Route
                path="support/:ticketId"
                element={protectedScreen("employee", <TicketDetailsPage />)}
              />
              <Route
                path="assets"
                element={protectedScreen("asset-admin", <AssetRegistryPage />)}
              />
              <Route
                path="assets/new"
                element={protectedScreen("asset-admin", <RegisterAssetPage />)}
              />
              <Route
                path="assets/:assetId"
                element={protectedScreen("asset-admin", <AssetDetailsPage />)}
              />
              <Route
                path="product-service/new"
                element={protectedScreen("product-service", <ProductIntakePage />)}
              />
              <Route
                path="product-service/:caseId/return"
                element={protectedScreen("product-service", <ProductReturnPage />)}
              />
              <Route path="*" element={<Navigate replace to="/" />} />
            </Route>
          </Route>
        </Routes>
      </BrowserRouter>
    </AuthProvider>
  );
}
