import type { ButtonHTMLAttributes } from "react";
import { cn } from "../../lib/cn";

type ButtonVariant = "primary" | "secondary" | "ghost" | "danger";

const variants: Record<ButtonVariant, string> = {
  primary: "border-brand-strong bg-brand-strong text-on-brand shadow-[0_5px_14px_rgba(19,84,143,0.2)] hover:border-brand-hover hover:bg-brand-hover hover:shadow-[0_7px_18px_rgba(19,84,143,0.25)] active:translate-y-px active:shadow-[0_3px_8px_rgba(19,84,143,0.2)]",
  secondary: "border-line bg-surface text-ink hover:border-brand/40 hover:bg-surface-secondary",
  ghost: "border-transparent bg-transparent text-ink-muted hover:bg-surface-secondary hover:text-ink",
  danger: "border-danger bg-danger text-on-brand hover:bg-danger-hover",
};

export function Button({ className, variant = "primary", type = "button", ...props }: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: ButtonVariant }) {
  return (
    <button
      type={type}
      className={cn(
        "inline-flex min-h-10 items-center justify-center gap-2 rounded-lg border px-4 py-2 text-sm font-semibold transition-[background-color,border-color,color,box-shadow,transform] duration-150 disabled:cursor-not-allowed disabled:translate-y-0 disabled:opacity-50 disabled:shadow-none",
        variants[variant],
        className,
      )}
      {...props}
    />
  );
}
