import React, { useState } from "react";
import { Eye, EyeOff, Lock } from "lucide-react";

interface PasswordInputProps {
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  autoComplete: "current-password" | "new-password";
  placeholder?: string;
  required?: boolean;
  disabled?: boolean;
  helperText?: string;
  minLength?: number;
  maxLength?: number;
}

export const PasswordInput: React.FC<PasswordInputProps> = ({
  id,
  label,
  value,
  onChange,
  autoComplete,
  placeholder = "Enter password",
  required = true,
  disabled = false,
  helperText,
  minLength,
  maxLength = 1024,
}) => {
  const [visible, setVisible] = useState(false);

  return (
    <div>
      <label htmlFor={id} className="block text-xs font-semibold text-text-primary mb-1">
        {label} {required && <span className="text-status-danger">*</span>}
      </label>
      <div className="relative">
        <Lock
          className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-text-secondary"
          aria-hidden="true"
        />
        <input
          id={id}
          type={visible ? "text" : "password"}
          required={required}
          disabled={disabled}
          autoComplete={autoComplete}
          minLength={minLength}
          maxLength={maxLength}
          placeholder={placeholder}
          value={value}
          onChange={(e) => onChange(e.target.value)}
          className="w-full rounded-lg border border-border-default bg-canvas pl-9 pr-10 py-2 text-sm text-text-primary placeholder:text-text-secondary/70 transition-[border-color,box-shadow] duration-150 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
        <button
          type="button"
          onClick={() => setVisible((prev) => !prev)}
          aria-label={visible ? `Hide ${label}` : `Show ${label}`}
          aria-pressed={visible}
          disabled={disabled}
          className="absolute right-2 top-1.5 flex h-7 w-7 items-center justify-center rounded-md text-text-secondary hover:bg-surface-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring cursor-pointer disabled:opacity-50"
        >
          {visible ? (
            <EyeOff className="h-4 w-4" aria-hidden="true" />
          ) : (
            <Eye className="h-4 w-4" aria-hidden="true" />
          )}
        </button>
      </div>
      {helperText && (
        <p className="mt-1 text-3xs text-text-secondary leading-relaxed">{helperText}</p>
      )}
    </div>
  );
};
