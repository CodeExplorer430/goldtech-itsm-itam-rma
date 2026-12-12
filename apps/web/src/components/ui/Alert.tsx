import React from "react";
import { AlertCircle, CheckCircle2, Info, AlertTriangle } from "lucide-react";
import clsx from "clsx";

interface AlertProps {
  type?: "info" | "success" | "warning" | "error";
  title?: string;
  children: React.ReactNode;
  className?: string;
}

export const Alert: React.FC<AlertProps> = ({
  type = "info",
  title,
  children,
  className,
}) => {
  const configs = {
    info: {
      container: "bg-tint-info-bg border-tint-info-border text-tint-info-text",
      icon: <Info className="h-5 w-5 text-status-info mt-0.5 shrink-0" aria-hidden="true" />,
    },
    success: {
      container: "bg-tint-success-bg border-tint-success-border text-tint-success-text",
      icon: <CheckCircle2 className="h-5 w-5 text-status-success mt-0.5 shrink-0" aria-hidden="true" />,
    },
    warning: {
      container: "bg-tint-warning-bg border-tint-warning-border text-tint-warning-text",
      icon: <AlertTriangle className="h-5 w-5 text-status-warning mt-0.5 shrink-0" aria-hidden="true" />,
    },
    error: {
      container: "bg-tint-danger-bg border-tint-danger-border text-tint-danger-text",
      icon: <AlertCircle className="h-5 w-5 text-status-danger mt-0.5 shrink-0" aria-hidden="true" />,
    },
  };

  const current = configs[type];

  return (
    <div
      role="alert"
      className={clsx(
        "alert-enter flex gap-3 rounded-xl border p-4 text-sm leading-relaxed",
        current.container,
        className
      )}
    >
      {current.icon}
      <div className="flex-1">
        {title && <h4 className="font-semibold mb-1">{title}</h4>}
        <div>{children}</div>
      </div>
    </div>
  );
};
