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
    success: "bg-status-success/10 text-status-success border-status-success/20",
    warning: "bg-status-warning/10 text-status-warning border-status-warning/20",
    danger: "bg-status-danger/10 text-status-danger border-status-danger/20",
    info: "bg-brand-primary/10 text-brand-primary border-brand-primary/20",
    gold: "bg-brand-gold-soft text-brand-gold border-brand-gold/30",
    neutral: "bg-surface-secondary text-text-secondary border-border-default",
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
