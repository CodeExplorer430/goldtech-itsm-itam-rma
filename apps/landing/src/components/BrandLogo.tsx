import { cn } from "../lib/cn";

type BrandLogoVariant = "auth" | "sidebar" | "landing";

const variants: Record<BrandLogoVariant, string> = {
  auth: "h-16",
  sidebar: "h-14",
  landing: "h-11 sm:h-12",
};

export function BrandLogo({ variant, className }: { variant: BrandLogoVariant; className?: string }) {
  return (
    <span
      className={cn(
        "inline-flex shrink-0 items-center [:root[data-theme='dark']_&]:rounded-md [:root[data-theme='dark']_&]:bg-white/95 [:root[data-theme='dark']_&]:px-2 [:root[data-theme='dark']_&]:py-1",
        variants[variant],
        className
      )}
    >
      <img
        src="/brand/goldtech-logo.png"
        alt="Goldtech International Distributors, Inc."
        className="h-full w-auto object-contain"
      />
    </span>
  );
}
