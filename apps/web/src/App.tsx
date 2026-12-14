import { BrowserRouter, Routes, Route, Navigate } from "react-router-dom";
import { AuthProvider } from "./lib/auth-context";
import { ThemeProvider } from "./lib/theme-context";
import { Shell } from "./components/layout/Shell";
import { TicketList } from "./routes/EmployeePortal/TicketList";
import { TicketCreate } from "./routes/EmployeePortal/TicketCreate";
import { TicketDetail } from "./routes/EmployeePortal/TicketDetail";
import { ManualIntakeForm } from "./routes/ManualIntake/ManualIntakeForm";
import { AssetList } from "./routes/AssetAdmin/AssetList";
import { AssetCreate } from "./routes/AssetAdmin/AssetCreate";
import { AssetDetail } from "./routes/AssetAdmin/AssetDetail";
import { QrLabelPrint } from "./routes/AssetAdmin/QrLabelPrint";
import { RmaList } from "./routes/RmaPortal/RmaList";
import { RmaIntake } from "./routes/RmaPortal/RmaIntake";
import { RmaRelease } from "./routes/RmaPortal/RmaRelease";
import { ExecutiveSummary } from "./routes/Reports/ExecutiveSummary";
import { ForgotPassword } from "./routes/Auth/ForgotPassword";
import { ResetPassword } from "./routes/Auth/ResetPassword";
import { ActivateAccount } from "./routes/Auth/ActivateAccount";
import { ProfileSecurity } from "./routes/Account/ProfileSecurity";
import { AccountList } from "./routes/AccountAdmin/AccountList";
import { AccountDetail } from "./routes/AccountAdmin/AccountDetail";

export default function App() {
  return (
    <ThemeProvider>
      <BrowserRouter>
        <AuthProvider>
          <Routes>
            {/* Public unauthenticated recovery & activation routes */}
            <Route path="/forgot-password" element={<ForgotPassword />} />
            <Route path="/reset-password" element={<ResetPassword />} />
            <Route path="/activate" element={<ActivateAccount />} />

            <Route element={<Shell />}>
              <Route index element={<TicketList />} />
              <Route path="tickets/new" element={<TicketCreate />} />
              <Route path="tickets/:id" element={<TicketDetail />} />
              <Route path="manual-intake" element={<ManualIntakeForm />} />
              <Route path="assets" element={<AssetList />} />
              <Route path="assets/new" element={<AssetCreate />} />
              <Route path="assets/:id" element={<AssetDetail />} />
              <Route path="assets/labels" element={<QrLabelPrint />} />
              <Route path="rma" element={<RmaList />} />
              <Route path="rma/new" element={<RmaIntake />} />
              <Route path="rma/release/:id" element={<RmaRelease />} />
              <Route path="reports" element={<ExecutiveSummary />} />
              <Route path="account" element={<ProfileSecurity />} />
              <Route path="accounts" element={<AccountList />} />
              <Route path="accounts/:id" element={<AccountDetail />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Route>
          </Routes>
        </AuthProvider>
      </BrowserRouter>
    </ThemeProvider>
  );
}
