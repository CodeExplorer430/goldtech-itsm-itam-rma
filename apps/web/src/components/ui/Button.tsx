import React from "react";
import clsx from "clsx";

export type ButtonVariant = "primary" | "secondary" | "outline" | "danger" | "ghost" | "gold";
export type ButtonSize = "sm" | "md" | "lg";

const baseStyles =
  "inline-flex items-center justify-center font-medium rounded-md transition-[background-color,border-color,color,transform,box-shadow] duration-150 active:scale-[0.985] focus:outline-none focus:ring-2 focus:ring-focus-ring focus:ring-offset-1 focus:ring-offset-canvas disabled:opacity-50 disabled:pointer-events-none cursor-pointer";

const sizeStyles: Record<ButtonSize, string> = {
  sm: "px-2.5 py-1 text-xs h-7",
  md: "px-3.5 py-1.5 text-xs h-9",
  lg: "px-4 py-2 text-sm h-10",
};

const variantStyles: Record<ButtonVariant, string> = {
  primary: "bg-brand-primary text-white hover:bg-brand-primary-hover",
  secondary: "bg-surface-secondary text-text-primary hover:bg-surface-hover border border-border-default",
  outline: "border border-border-default bg-surface-pure text-text-primary hover:bg-surface-secondary",
  danger: "bg-status-danger-solid text-white hover:bg-status-danger-hover",
  ghost: "text-text-primary hover:bg-surface-secondary",
  gold: "bg-brand-gold-solid text-white hover:bg-brand-gold-hover",
};

export function buttonVariants({
  variant = "primary",
  size = "md",
  className,
}: {
  variant?: ButtonVariant;
  size?: ButtonSize;
  className?: string;
} = {}): string {
  return clsx(baseStyles, sizeStyles[size], variantStyles[variant], className);
}

interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant;
  size?: ButtonSize;
  isLoading?: boolean;
}

export const Button: React.FC<ButtonProps> = ({
  children,
  variant = "primary",
  size = "md",
  isLoading = false,
  className,
  disabled,
  ...props
}) => {
  return (
    <button
      className={buttonVariants({ variant, size, className })}
      disabled={disabled || isLoading}
      {...props}
    >
      {isLoading && (
        <svg
          className="animate-spin -ml-1 mr-2 h-3.5 w-3.5 text-current"
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          aria-hidden="true"
        >
          <circle className="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" strokeWidth="4" />
          <path
            className="opacity-75"
            fill="currentColor"
            d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z"
          />
        </svg>
      )}
      {children}
    </button>
  );
};
