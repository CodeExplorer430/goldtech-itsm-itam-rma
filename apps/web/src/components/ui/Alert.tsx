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
      container: "bg-sky-50 border-sky-200 text-sky-900",
      icon: <Info className="h-5 w-5 text-sky-600 mt-0.5 shrink-0" />,
    },
    success: {
      container: "bg-emerald-50 border-emerald-200 text-emerald-900",
      icon: <CheckCircle2 className="h-5 w-5 text-emerald-600 mt-0.5 shrink-0" />,
    },
    warning: {
      container: "bg-amber-50 border-amber-200 text-amber-900",
      icon: <AlertTriangle className="h-5 w-5 text-amber-600 mt-0.5 shrink-0" />,
    },
    error: {
      container: "bg-rose-50 border-rose-200 text-rose-900",
      icon: <AlertCircle className="h-5 w-5 text-rose-600 mt-0.5 shrink-0" />,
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
