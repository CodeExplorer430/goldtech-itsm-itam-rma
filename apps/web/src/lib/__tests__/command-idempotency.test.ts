import { describe, it, expect } from "vitest";
import {
  ApiError,
  buildCommandFingerprint,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../api-client";

describe("Stable command idempotency keys", () => {
  it("persists the same key across retries of identical commandUrl + version + body", () => {
    const fp1 = buildCommandFingerprint("/api/v1/tickets/123/worklogs", 4, {
      text: "Checked power rail",
    });
    const first = resolvePendingCommandKey(null, fp1);

    const fpRetry = buildCommandFingerprint("/api/v1/tickets/123/worklogs", 4, {
      text: "Checked power rail",
    });
    const second = resolvePendingCommandKey(first, fpRetry);

    expect(second).toBe(first);
    expect(second.key).toBe(first.key);
    expect(second.key.length).toBeLessThanOrEqual(128);
  });

  it("rotates the key when body, version, or commandUrl changes", () => {
    const initial: PendingCommandKeyState = resolvePendingCommandKey(
      null,
      buildCommandFingerprint("/api/v1/tickets/123/worklogs", 4, { text: "Note A" })
    );

    const changedBody = resolvePendingCommandKey(
      initial,
      buildCommandFingerprint("/api/v1/tickets/123/worklogs", 4, { text: "Note B" })
    );
    expect(changedBody.key).not.toBe(initial.key);

    const changedVersion = resolvePendingCommandKey(
      initial,
      buildCommandFingerprint("/api/v1/tickets/123/worklogs", 5, { text: "Note A" })
    );
    expect(changedVersion.key).not.toBe(initial.key);

    const changedUrl = resolvePendingCommandKey(
      initial,
      buildCommandFingerprint("/api/v1/tickets/123/resolve", 4, { text: "Note A" })
    );
    expect(changedUrl.key).not.toBe(initial.key);
  });

  it("preserves key on transient/network errors and rotates only on definitive non-retryable 4xx", () => {
    expect(shouldRotateCommandKey(new TypeError("Network error"))).toBe(false);
    expect(
      shouldRotateCommandKey(new ApiError(503, { title: "Unavailable", status: 503 }))
    ).toBe(false);
    expect(
      shouldRotateCommandKey(new ApiError(429, { title: "Rate limited", status: 429 }))
    ).toBe(false);
    expect(
      shouldRotateCommandKey(new ApiError(408, { title: "Timeout", status: 408 }))
    ).toBe(false);

    expect(
      shouldRotateCommandKey(
        new ApiError(412, { title: "Precondition Failed", status: 412, code: "stale_version" })
      )
    ).toBe(true);
    expect(
      shouldRotateCommandKey(
        new ApiError(403, { title: "Forbidden", status: 403, code: "forbidden" })
      )
    ).toBe(true);
    expect(
      shouldRotateCommandKey(
        new ApiError(409, { title: "Conflict", status: 409, code: "diagnosis_required" })
      )
    ).toBe(true);
  });
});
