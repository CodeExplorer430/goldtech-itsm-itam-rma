import { ErrorBoundary } from "./components/ErrorBoundary";
import { ThemeProvider } from "./theme/ThemeContext";
import { LandingPage } from "./app/LandingPage";

export function App() {
  return (
    <ErrorBoundary>
      <ThemeProvider>
        <LandingPage />
      </ThemeProvider>
    </ErrorBoundary>
  );
}

export default App;
