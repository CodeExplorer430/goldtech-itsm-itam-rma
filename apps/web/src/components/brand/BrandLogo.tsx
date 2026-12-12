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
        <div className="brand-logo-frame relative h-16 w-48 flex items-center justify-center overflow-hidden">
          <img
            src="/brand/goldtech-logo.png"
            alt="Goldtech International Distributors, Inc."
            className="h-full w-full object-contain"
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
        <div className="brand-logo-frame relative h-8 w-28 shrink-0 overflow-hidden">
          <img
            src="/brand/goldtech-logo.png"
            alt="Goldtech"
            className="h-full w-full object-contain"
          />
        </div>
      </div>
    );
  }

  // Default "header" variant
  return (
    <div className={clsx("flex items-center gap-2.5", className)}>
      <div className="brand-logo-frame relative h-8 w-28 shrink-0 overflow-hidden">
        <img
          src="/brand/goldtech-logo.png"
          alt="Goldtech International Distributors"
          className="h-full w-full object-contain"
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
