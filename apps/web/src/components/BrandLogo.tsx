import { cn } from "../lib/cn";

type BrandLogoVariant = "auth" | "sidebar" | "landing";

const variants: Record<BrandLogoVariant, { frame: string; image: string }> = {
  auth: {
    frame: "h-[148px] w-[300px] bg-transparent",
    image: "size-[232px]",
  },
  sidebar: {
    frame: "h-[112px] w-full bg-transparent",
    image: "size-[196px]",
  },
  landing: {
    frame: "h-[76px] w-[200px] bg-transparent",
    image: "size-[148px]",
  },
};

export function BrandLogo({ variant, className }: { variant: BrandLogoVariant; className?: string }) {
  const styles = variants[variant];

  return (
    <span className={cn("relative block shrink-0 overflow-hidden", styles.frame, className)}>
      <img
        src="/brand/goldtech-logo.png"
        alt="Goldtech International Distributors, Inc."
        className={cn("absolute top-1/2 left-1/2 max-w-none -translate-x-1/2 -translate-y-1/2 object-contain", styles.image)}
      />
    </span>
  );
}
