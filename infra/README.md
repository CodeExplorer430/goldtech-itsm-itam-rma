# Infrastructure (development-only)

`compose.yaml` starts PostgreSQL and a minimal API scaffold. Use `.env` copied from root `.env.example` and a unique local password. No EF migration or health-ready database check is implemented. API localhost HTTP port is for development only; production requires configured HTTPS reverse proxy, identity, authorized firewall and backup validation.
