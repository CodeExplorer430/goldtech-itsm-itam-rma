import React from "react";
import clsx from "clsx";
import { DistributionItem, DistributionTone, TrendBucket } from "../../lib/analytics";

const TONE_TEXT: Record<DistributionTone, string> = {
  brand: "text-brand-primary",
  success: "text-status-success",
  warning: "text-status-warning",
  danger: "text-status-danger",
  neutral: "text-text-secondary",
};

const TONE_BG: Record<DistributionTone, string> = {
  brand: "bg-brand-primary",
  success: "bg-status-success",
  warning: "bg-status-warning",
  danger: "bg-status-danger",
  neutral: "bg-text-secondary",
};

export interface VolumeTrendChartProps {
  buckets: TrendBucket[];
  ariaLabel?: string;
  emptyMessage?: string;
}

export const VolumeTrendChart: React.FC<VolumeTrendChartProps> = ({
  buckets,
  ariaLabel = "Support request volume trend chart",
  emptyMessage = "No support requests recorded in this period.",
}) => {
  if (buckets.length === 0) {
    return (
      <div className="flex h-44 items-center justify-center rounded-lg border border-dashed border-border-default bg-canvas px-4 text-xs text-text-secondary">
        {emptyMessage}
      </div>
    );
  }

  const maxCount = Math.max(1, ...buckets.map((b) => b.count));
  const chartLeft = 30;
  const chartRight = 588;
  const chartTop = 22;
  const chartBottom = 148;
  const plotWidth = chartRight - chartLeft;
  const plotHeight = chartBottom - chartTop;
  const slotWidth = plotWidth / buckets.length;
  const barWidth = Math.max(10, Math.min(44, slotWidth * 0.62));
  const labelStride = buckets.length > 8 ? 2 : 1;
  const uniqueTicks = Array.from(new Set([0, Math.ceil(maxCount / 2), maxCount]));

  return (
    <div className="w-full">
      <svg
        viewBox="0 0 600 180"
        role="img"
        aria-label={ariaLabel}
        className="h-44 w-full sm:h-48 overflow-visible"
      >
        {uniqueTicks.map((tick) => {
          const y = chartBottom - (tick / maxCount) * plotHeight;
          return (
            <g key={tick}>
              <line
                x1={chartLeft}
                y1={y}
                x2={chartRight}
                y2={y}
                className="stroke-border-default"
                strokeWidth="1"
                strokeDasharray={tick === 0 ? undefined : "3 3"}
              />
              <text
                x={chartLeft - 6}
                y={y + 3}
                textAnchor="end"
                className="fill-text-secondary text-[10px]"
              >
                {tick}
              </text>
            </g>
          );
        })}

        {buckets.map((bucket, idx) => {
          const centerX = chartLeft + slotWidth * idx + slotWidth / 2;
          const x = centerX - barWidth / 2;
          const barHeight = bucket.count > 0 ? Math.max(4, (bucket.count / maxCount) * plotHeight) : 2;
          const y = chartBottom - barHeight;
          const showXLabel = idx % labelStride === 0 || idx === buckets.length - 1;

          return (
            <g key={bucket.key}>
              <rect
                x={x}
                y={y}
                width={barWidth}
                height={barHeight}
                rx={bucket.count > 0 ? 4 : 1}
                fill="currentColor"
                className={
                  bucket.count > 0
                    ? "text-brand-primary transition-opacity hover:opacity-80"
                    : "text-border-default opacity-60"
                }
              >
                <title>{`${bucket.label}: ${bucket.count} request${bucket.count === 1 ? "" : "s"}`}</title>
              </rect>
              {bucket.count > 0 && (
                <text
                  x={centerX}
                  y={Math.max(12, y - 5)}
                  textAnchor="middle"
                  className="fill-text-primary text-[10px] font-semibold"
                >
                  {bucket.count}
                </text>
              )}
              {showXLabel && (
                <text
                  x={centerX}
                  y={chartBottom + 18}
                  textAnchor="middle"
                  className="fill-text-secondary text-[10px]"
                >
                  {bucket.label}
                </text>
              )}
            </g>
          );
        })}
      </svg>
    </div>
  );
};

export interface HorizontalDistributionChartProps {
  items: DistributionItem[];
  ariaLabel: string;
  emptyMessage?: string;
}

export const HorizontalDistributionChart: React.FC<HorizontalDistributionChartProps> = ({
  items,
  ariaLabel,
  emptyMessage = "No records to display.",
}) => {
  if (items.length === 0) {
    return (
      <div className="rounded-lg border border-dashed border-border-default bg-canvas px-4 py-6 text-center text-xs text-text-secondary">
        {emptyMessage}
      </div>
    );
  }

  return (
    <div className="space-y-2.5" role="list" aria-label={ariaLabel}>
      {items.map((item) => {
        const clampedPct = Math.max(0, Math.min(100, item.percent));
        const fillWidth = item.count > 0 ? Math.max(4, Math.round((clampedPct / 100) * 200)) : 0;

        return (
          <div key={item.key} role="listitem" className="space-y-1">
            <div className="flex items-center justify-between gap-2 text-xs">
              <span className="truncate font-medium text-text-primary">
                <span>{item.label}</span>
              </span>
              <span className="shrink-0 tabular-nums text-text-secondary">
                <strong className="font-semibold text-text-primary">{item.count}</strong> ({clampedPct}%)
              </span>
            </div>
            <svg
              viewBox="0 0 200 8"
              preserveAspectRatio="none"
              role="img"
              aria-label={`${item.label}: ${item.count} (${clampedPct}%)`}
              className="block h-2 w-full overflow-hidden rounded-full"
            >
              <rect x="0" y="0" width="200" height="8" rx="4" fill="currentColor" className="text-surface-secondary" />
              {fillWidth > 0 && (
                <rect
                  x="0"
                  y="0"
                  width={fillWidth}
                  height="8"
                  rx="4"
                  fill="currentColor"
                  className={TONE_TEXT[item.tone ?? "brand"]}
                />
              )}
            </svg>
          </div>
        );
      })}
    </div>
  );
};

export interface DonutShareChartProps {
  percentage: number;
  primaryLabel: string;
  primaryCount: number;
  secondaryLabel: string;
  secondaryCount: number;
  centerCaption: string;
  ariaLabel: string;
  tone?: DistributionTone;
}

export const DonutShareChart: React.FC<DonutShareChartProps> = ({
  percentage,
  primaryLabel,
  primaryCount,
  secondaryLabel,
  secondaryCount,
  centerCaption,
  ariaLabel,
  tone = "success",
}) => {
  const clamped = Math.max(0, Math.min(100, Math.round(percentage)));
  const radius = 46;
  const circumference = 2 * Math.PI * radius;
  const dashOffset = circumference * (1 - clamped / 100);

  return (
    <div className="flex flex-col items-center gap-4 sm:flex-row sm:items-center sm:justify-between">
      <svg viewBox="0 0 120 120" role="img" aria-label={ariaLabel} className="h-32 w-32 shrink-0">
        <circle cx="60" cy="60" r={radius} fill="none" stroke="currentColor" strokeWidth="12" className="text-surface-secondary" />
        <circle
          cx="60"
          cy="60"
          r={radius}
          fill="none"
          stroke="currentColor"
          strokeWidth="12"
          strokeLinecap="round"
          strokeDasharray={circumference.toFixed(2)}
          strokeDashoffset={dashOffset.toFixed(2)}
          transform="rotate(-90 60 60)"
          className={TONE_TEXT[tone]}
        />
        <text x="60" y="58" textAnchor="middle" className="fill-text-primary text-lg font-bold tabular-nums">
          {clamped}%
        </text>
        <text x="60" y="74" textAnchor="middle" className="fill-text-secondary text-[10px]">
          {centerCaption}
        </text>
      </svg>

      <div className="w-full space-y-2.5 text-xs">
        <div className="flex items-center justify-between gap-2 rounded-lg border border-border-default bg-canvas px-3 py-2">
          <div className="flex items-center gap-2 min-w-0">
            <span className={clsx("h-2.5 w-2.5 shrink-0 rounded-full", TONE_BG[tone])} aria-hidden="true" />
            <span className="truncate font-medium text-text-primary">{primaryLabel}</span>
          </div>
          <span className="font-bold tabular-nums text-text-primary">{primaryCount}</span>
        </div>

        <div className="flex items-center justify-between gap-2 rounded-lg border border-border-default bg-canvas px-3 py-2">
          <div className="flex items-center gap-2 min-w-0">
            <span className="h-2.5 w-2.5 shrink-0 rounded-full bg-border-default" aria-hidden="true" />
            <span className="truncate font-medium text-text-primary">{secondaryLabel}</span>
          </div>
          <span className="font-bold tabular-nums text-text-primary">{secondaryCount}</span>
        </div>
      </div>
    </div>
  );
};
