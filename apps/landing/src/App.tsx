import { ThemeProvider } from "./theme/ThemeContext";
import { LandingPage } from "./app/LandingPage";

export function App() {
  return (
    <ThemeProvider>
      <LandingPage />
    </ThemeProvider>
  );
}

export default App;
