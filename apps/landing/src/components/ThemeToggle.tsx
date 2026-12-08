import { Moon, Sun } from "lucide-react";
import { useTheme } from "../theme/ThemeContext";
import { cn } from "../lib/cn";

export function ThemeToggle({ className }: { className?: string }) {
  const { theme, toggleTheme } = useTheme();
  const nextTheme = theme === "light" ? "dark" : "light";
  return (
    <button
      type="button"
      onClick={toggleTheme}
      className={cn("inline-flex size-10 items-center justify-center rounded-lg border border-line bg-surface text-ink-muted transition hover:border-brand/40 hover:bg-surface-secondary hover:text-ink", className)}
      aria-label={`Switch to ${nextTheme} mode`}
      title={`Switch to ${nextTheme} mode`}
    >
      {theme === "light" ? <Moon className="size-[18px]" aria-hidden="true" /> : <Sun className="size-[18px]" aria-hidden="true" />}
    </button>
  );
}
