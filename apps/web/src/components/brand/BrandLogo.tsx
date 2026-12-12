import React from "react";
import clsx from "clsx";

export type BrandLogoVariant = "header" | "auth" | "sidebar";

interface BrandLogoProps {
  variant?: BrandLogoVariant;
  className?: string;
  showSubtitle?: boolean;
}

export const BrandLogo: React.FC<BrandLogoProps> = ({
  variant = "header",
  className,
  showSubtitle = false,
}) => {
  if (variant === "auth") {
    return (
      <div className={clsx("flex flex-col items-center gap-2", className)}>
        <div className="brand-logo-frame inline-flex items-center justify-center shrink-0">
          <img
            src="/brand/goldtech-logo.png"
            alt="Goldtech International Distributors, Inc."
            className="h-14 sm:h-16 w-auto object-contain"
          />
        </div>
        {showSubtitle && (
          <p className="text-3xs font-semibold tracking-wider text-text-secondary uppercase">
            Goldtech Service Portal
          </p>
        )}
      </div>
    );
  }

  if (variant === "sidebar") {
    return (
      <div className={clsx("flex items-center gap-2.5 px-3 py-2", className)}>
        <div className="brand-logo-frame inline-flex items-center shrink-0">
          <img
            src="/brand/goldtech-logo.png"
            alt="Goldtech"
            className="h-10 w-auto object-contain"
          />
        </div>
      </div>
    );
  }

  // Default "header" variant
  return (
    <div className={clsx("flex items-center gap-2.5", className)}>
      <div className="brand-logo-frame inline-flex items-center shrink-0">
        <img
          src="/brand/goldtech-logo.png"
          alt="Goldtech International Distributors"
          className="h-9 sm:h-10 w-auto object-contain"
        />
      </div>
      <div className="hidden sm:block border-l border-border-default pl-2.5">
        <span className="block text-3xs font-semibold tracking-wider text-text-secondary uppercase leading-none">
          Goldtech
        </span>
        <span className="text-xs font-bold text-text-primary leading-tight">
          Service Portal
        </span>
      </div>
    </div>
  );
};
