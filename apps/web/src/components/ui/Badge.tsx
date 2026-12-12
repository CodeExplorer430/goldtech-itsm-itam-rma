import React from "react";
import clsx from "clsx";

interface BadgeProps {
  children: React.ReactNode;
  variant?: "default" | "success" | "warning" | "danger" | "info" | "gold" | "neutral";
  className?: string;
}

export const Badge: React.FC<BadgeProps> = ({ children, variant = "default", className }) => {
  const variantStyles = {
    default: "bg-surface-secondary text-text-primary border-border-default",
    success: "bg-tint-success-bg text-status-success border-tint-success-border",
    warning: "bg-tint-warning-bg text-status-warning border-tint-warning-border",
    danger: "bg-tint-danger-bg text-status-danger border-tint-danger-border",
    info: "bg-tint-info-bg text-tint-info-text border-tint-info-border",
    gold: "bg-brand-gold-soft text-brand-gold-text border-brand-gold/40",
    neutral: "bg-tint-neutral-bg text-tint-neutral-text border-tint-neutral-border",
  };

  return (
    <span
      className={clsx(
        "inline-flex items-center px-2 py-0.5 rounded-full text-3xs font-semibold border",
        variantStyles[variant],
        className
      )}
    >
      {children}
    </span>
  );
};
