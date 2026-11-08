# Staging composition

See ../../docs/operations/staging-gateway.md and .env.example. Compose requires explicit secrets/source paths; it does not silently use development credentials. Run `docker compose --env-file <operator-file> -f infra/staging/compose.yaml config --quiet` first. Migration/provision jobs use profile `maintenance` and must be invoked explicitly. Keep deployment private pending review.
