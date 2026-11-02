import type { InputHTMLAttributes, ReactNode, SelectHTMLAttributes, TextareaHTMLAttributes } from "react";
import { cn } from "../../lib/cn";

export const controlClass = "min-h-11 w-full rounded-lg border border-line bg-surface px-3.5 py-2.5 text-sm text-ink shadow-[0_1px_2px_rgba(35,52,73,0.04)] transition placeholder:text-placeholder hover:border-brand/40 focus:border-brand focus:ring-3 focus:ring-brand/10 disabled:cursor-not-allowed disabled:bg-surface-secondary disabled:text-ink-muted";

type FieldProps = {
  label: string;
  htmlFor: string;
  hint?: string;
  error?: string;
  optional?: boolean;
  children: ReactNode;
  className?: string;
};

export function Field({ label, htmlFor, hint, error, optional, children, className }: FieldProps) {
  const hintId = hint ? `${htmlFor}-hint` : undefined;
  const errorId = error ? `${htmlFor}-error` : undefined;
  return (
    <div className={className}>
      <div className="mb-2 flex items-baseline justify-between gap-3">
        <label className="text-sm font-semibold text-ink" htmlFor={htmlFor}>{label}</label>
        {optional ? <span className="text-xs text-ink-muted">Optional</span> : null}
      </div>
      {children}
      {error ? <p id={errorId} className="mt-2 text-sm font-medium text-danger" role="alert">{error}</p> : null}
      {!error && hint ? <p id={hintId} className="mt-2 text-xs leading-5 text-ink-muted">{hint}</p> : null}
    </div>
  );
}

export function Input(props: InputHTMLAttributes<HTMLInputElement>) {
  return <input {...props} className={cn(controlClass, props.className)} />;
}

export function Select(props: SelectHTMLAttributes<HTMLSelectElement>) {
  return <select {...props} className={cn(controlClass, props.className)} />;
}

export function Textarea(props: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return <textarea {...props} className={cn(controlClass, "min-h-32 resize-y leading-6", props.className)} />;
}
