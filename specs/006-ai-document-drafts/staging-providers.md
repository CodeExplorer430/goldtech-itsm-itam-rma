# Addendum: synthetic staging transports

Status: user-authorized implementation scope for synthetic academic experiments, not production acceptance. Preserve SPEC-006's ownership, source authorization, conservative fidelity and write-free generation. Human security review is required before merge.

Extend the existing provider interface with local OpenAI-compatible transport and opt-in fixed-origin OpenRouter/Hugging Face transports. The remote exception is limited to isolated synthetic Staging deployments with explicit operator flags and server-held credentials. Local mandatory-pilot behavior stays the default; no confidential processing or paid resource authorization is inferred.

Acceptance: disabled/unconfigured/unknown providers make zero network calls; every external gate is required; local origins are strictly validated; redirect/cookie/proxy forwarding is disabled; request cancellation and total timeout are bounded; 429/5xx retries respect bounded server delay; circuit opens after repeated failed generations and recovers after cooldown. Normalize malformed/oversized/tool-call responses, retain fidelity rejection and expose only unqualified review-required provenance. Ordinary save paths remain independent. No schema changes.

See docs/ai/staging-providers.md for exact operator settings, wire-additive provenance, limitations and verification evidence.
