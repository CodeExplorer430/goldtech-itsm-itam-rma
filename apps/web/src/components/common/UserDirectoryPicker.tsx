import React, { useEffect, useId, useRef, useState } from "react";
import { Search, UserCheck, X, AlertCircle } from "lucide-react";
import {
  DirectoryKind,
  fetchDirectoryEntries,
  formatDirectoryEntryLabel,
  MAX_DIRECTORY_QUERY_LENGTH,
} from "../../lib/directory";
import { formatApiError } from "../../lib/api-client";
import { DirectoryEntry } from "../../lib/types";

export interface UserDirectoryPickerProps {
  id: string;
  kind: DirectoryKind;
  label: string;
  value: string;
  selectedEntry?: DirectoryEntry | null;
  onChange: (userId: string, entry: DirectoryEntry | null) => void;
  placeholder?: string;
  helperText?: string;
  required?: boolean;
  allowClear?: boolean;
  disabled?: boolean;
  emptyNotice?: string;
}

export const UserDirectoryPicker: React.FC<UserDirectoryPickerProps> = ({
  id,
  kind,
  label,
  value,
  selectedEntry = null,
  onChange,
  placeholder,
  helperText,
  required = false,
  allowClear = true,
  disabled = false,
  emptyNotice,
}) => {
  const generatedId = useId();
  const listboxId = `${id || generatedId}-listbox`;
  const containerRef = useRef<HTMLDivElement>(null);

  const [query, setQuery] = useState("");
  const [entries, setEntries] = useState<DirectoryEntry[]>([]);
  const [knownEntry, setKnownEntry] = useState<DirectoryEntry | null>(selectedEntry);
  const [isOpen, setIsOpen] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [hasLoadedOnce, setHasLoadedOnce] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [activeIndex, setActiveIndex] = useState(-1);

  useEffect(() => {
    if (selectedEntry && selectedEntry.id === value) {
      setKnownEntry(selectedEntry);
    } else if (!value) {
      setKnownEntry(null);
    } else if (knownEntry && knownEntry.id !== value) {
      const match = entries.find((item) => item.id === value) ?? null;
      setKnownEntry(match);
    }
  }, [value, selectedEntry, entries, knownEntry]);

  useEffect(() => {
    if (!isOpen || disabled) return;

    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      setIsLoading(true);
      setLoadError(null);
      try {
        const items = await fetchDirectoryEntries(kind, query, {
          signal: controller.signal,
        });
        if (!controller.signal.aborted) {
          setEntries(items);
          setHasLoadedOnce(true);
          setActiveIndex(items.length > 0 ? 0 : -1);
          if (value) {
            const matched = items.find((item) => item.id === value);
            if (matched) setKnownEntry(matched);
          }
        }
      } catch (err) {
        if (!controller.signal.aborted) {
          setEntries([]);
          setHasLoadedOnce(true);
          setActiveIndex(-1);
          setLoadError(formatApiError(err, "Could not load account directory."));
        }
      } finally {
        if (!controller.signal.aborted) {
          setIsLoading(false);
        }
      }
    }, 200);

    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [isOpen, query, kind, disabled, value]);

  useEffect(() => {
    if (!isOpen) return;
    const handlePointerDown = (event: MouseEvent) => {
      if (containerRef.current && !containerRef.current.contains(event.target as Node)) {
        setIsOpen(false);
      }
    };
    document.addEventListener("mousedown", handlePointerDown);
    return () => document.removeEventListener("mousedown", handlePointerDown);
  }, [isOpen]);

  const handleSelect = (entry: DirectoryEntry) => {
    setKnownEntry(entry);
    onChange(entry.id, entry);
    setQuery("");
    setIsOpen(false);
    setActiveIndex(-1);
  };

  const handleClear = () => {
    setKnownEntry(null);
    onChange("", null);
    setQuery("");
    setActiveIndex(-1);
  };

  const handleKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (disabled) return;

    if (event.key === "ArrowDown") {
      event.preventDefault();
      if (!isOpen) {
        setIsOpen(true);
        return;
      }
      if (entries.length > 0) {
        setActiveIndex((prev) => (prev + 1) % entries.length);
      }
      return;
    }

    if (event.key === "ArrowUp") {
      event.preventDefault();
      if (!isOpen) {
        setIsOpen(true);
        return;
      }
      if (entries.length > 0) {
        setActiveIndex((prev) => (prev <= 0 ? entries.length - 1 : prev - 1));
      }
      return;
    }

    if (event.key === "Enter" && isOpen) {
      if (activeIndex >= 0 && activeIndex < entries.length) {
        event.preventDefault();
        handleSelect(entries[activeIndex]);
      }
      return;
    }

    if (event.key === "Escape") {
      setIsOpen(false);
      setActiveIndex(-1);
    }
  };

  const defaultPlaceholder =
    kind === "technicians"
      ? "Search enabled technicians by name or username..."
      : "Search enabled employees by name or username...";

  const defaultEmptyNotice =
    kind === "technicians"
      ? "No matching enabled technicians found. Only existing enabled accounts can be selected."
      : "No matching enabled employees found. New accounts cannot be created here.";

  const activeOptionId =
    isOpen && activeIndex >= 0 && activeIndex < entries.length
      ? `${listboxId}-opt-${activeIndex}`
      : undefined;

  return (
    <div ref={containerRef} className="space-y-1.5">
      <label htmlFor={id} className="block text-xs font-semibold text-text-primary">
        {label} {required && <span className="text-status-danger">*</span>}
      </label>

      {value && (
        <div className="flex items-center justify-between gap-2 rounded-md border border-brand-primary/30 bg-brand-primary/5 px-2.5 py-1.5 text-xs">
          <div className="flex items-center gap-1.5 min-w-0">
            <UserCheck className="h-3.5 w-3.5 text-brand-primary shrink-0" aria-hidden="true" />
            <span className="font-medium text-text-primary truncate">
              {knownEntry
                ? formatDirectoryEntryLabel(knownEntry)
                : `Selected account (${value.slice(0, 8)}...)`}
            </span>
          </div>
          {allowClear && !disabled && (
            <button
              type="button"
              onClick={handleClear}
              aria-label={`Clear ${label}`}
              className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-3xs font-medium text-text-secondary hover:bg-surface-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring cursor-pointer"
            >
              <X className="h-3 w-3" aria-hidden="true" />
              <span>Clear</span>
            </button>
          )}
        </div>
      )}

      <div className="relative">
        <Search
          className="pointer-events-none absolute left-2.5 top-2 h-3.5 w-3.5 text-text-secondary"
          aria-hidden="true"
        />
        <input
          id={id}
          type="text"
          role="combobox"
          aria-autocomplete="list"
          aria-expanded={isOpen}
          aria-controls={listboxId}
          aria-activedescendant={activeOptionId}
          disabled={disabled}
          maxLength={MAX_DIRECTORY_QUERY_LENGTH}
          placeholder={placeholder ?? defaultPlaceholder}
          value={query}
          onFocus={() => setIsOpen(true)}
          onChange={(e) => {
            setQuery(e.target.value);
            setIsOpen(true);
          }}
          onKeyDown={handleKeyDown}
          className="w-full rounded-md border border-border-default bg-white pl-8 pr-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />

        {isOpen && !disabled && (
          <div
            id={listboxId}
            role="listbox"
            aria-label={label}
            className="absolute z-30 mt-1 max-h-56 w-full overflow-y-auto rounded-md border border-border-default bg-surface-pure shadow-lg"
          >
            {isLoading ? (
              <div className="px-3 py-2.5 text-xs text-text-secondary">
                Searching enabled accounts...
              </div>
            ) : loadError ? (
              <div
                role="alert"
                className="flex items-start gap-2 px-3 py-2.5 text-xs text-status-danger"
              >
                <AlertCircle className="h-3.5 w-3.5 shrink-0 mt-0.5" aria-hidden="true" />
                <span>{loadError}</span>
              </div>
            ) : entries.length === 0 && hasLoadedOnce ? (
              <div className="px-3 py-2.5 text-xs text-text-secondary">
                {emptyNotice ?? defaultEmptyNotice}
              </div>
            ) : (
              entries.map((entry, index) => {
                const isSelected = entry.id === value;
                const isActive = index === activeIndex;
                return (
                  <button
                    key={entry.id}
                    id={`${listboxId}-opt-${index}`}
                    type="button"
                    role="option"
                    aria-selected={isSelected}
                    onMouseDown={(e) => e.preventDefault()}
                    onMouseEnter={() => setActiveIndex(index)}
                    onClick={() => handleSelect(entry)}
                    className={`flex w-full items-center justify-between gap-2 px-3 py-2 text-left text-xs transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring ${
                      isActive
                        ? "bg-surface-secondary text-text-primary"
                        : "text-text-primary hover:bg-surface-secondary/60"
                    }`}
                  >
                    <span className="truncate font-medium">
                      {formatDirectoryEntryLabel(entry)}
                    </span>
                    {isSelected && (
                      <span className="text-3xs font-semibold text-brand-primary shrink-0">
                        Selected
                      </span>
                    )}
                  </button>
                );
              })
            )}
          </div>
        )}
      </div>

      {helperText && <p className="text-3xs text-text-secondary">{helperText}</p>}
    </div>
  );
};
