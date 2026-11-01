# Deployment runbook — development only

**No Goldtech infrastructure has been provisioned or approved.** Initial preference: isolated Linux VM/container host for API/PostgreSQL, restricted reverse proxy with HTTPS, separately installed signed WPF client on supported Windows, Android app on approved device; Ollama isolated on dedicated compatible hardware if proven suitable.

Before pilot: approve host/network, access inventory, firewall/TLS, database ownership and credentials, backup/recovery, log retention, user onboarding, model licensing and sizing, secure secrets injection, incident/rollback plan and acceptance test schedule. Do not migrate historical files without signed-off mapping and validation.

Local Compose supports dev Postgres and optional API scaffold; it has no production TLS, HA or backup. Do not expose Postgres/AI network interfaces broadly. WPF must never target XP/7. Production deployment requires client authorization and observed restore test.
