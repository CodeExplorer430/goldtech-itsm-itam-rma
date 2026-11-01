# Getting started — initial bootstrap

## Prerequisites

- Git, Python 3.11+, .NET SDK 10, Node.js meeting Vite's current engine range (typically Node >=20.19 or 22.12), npm, Flutter stable/Android SDK, Docker/Compose (optional), Windows 10/11 test host for WPF, editor/IDE.
- Package download access and **approval to use development machines**. No company LAN/service configuration is assumed.
- Run `python3 scripts/verify.py --scope bootstrap` first.

## Server skeleton

```bash
dotnet restore src/Goldtech.Api/Goldtech.Api.csproj
dotnet run --project src/Goldtech.Api/Goldtech.Api.csproj --launch-profile https
# development: https://localhost:7080/health/live
# development: https://localhost:7080/openapi/v1.json
```

Use `dotnet dev-certs https --trust` only on your own development machine after reviewing its effect. The starter deliberately has **no authenticated business endpoints, entities or database migrations**.

## Web skeleton

```bash
cd apps/web
npm install            # first time, produces package-lock.json — review and commit it
npm run dev
npm run check
```

Copy `.env.example` from the web folder to `.env.local`, adjust the local API URL. With backend dev HTTPS, trust your local .NET dev certificate. The web skeleton uses Tailwind and has a shadcn/ui CLI configuration; after reviewing the planned components run `npx shadcn@latest add button card` (then commit generated files). **Never write confidential client data into the page or fixtures.**

## WPF skeleton (Windows only)

```powershell
dotnet restore apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj
dotnet build apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj -c Release
dotnet run --project apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj
```

WPF UI Fluent resources are configured. The scaffold does not yet implement login/queues/AI or API calls. Ubuntu code edits and optional cross-target build are not substitutes for native Windows UI validation.

## Flutter skeleton

Flutter SDK was not available during archive generation, so the native Android runner is intentionally absent. From `apps/mobile` run:

```bash
flutter create --platforms=android .
flutter pub get
flutter analyze
flutter test
flutter run
```

Inspect proposed overwrites before accepting. Keep the supplied `lib/main.dart`, `test/widget_test.dart`, `pubspec.yaml` and project rules. Commit newly generated `android/`, `pubspec.lock`, and generated platform metadata while excluding signing keys and local SDK paths. QR scanning and API calls await a feature spec.

## Local PostgreSQL

```bash
cp .env.example .env
# set a strong local POSTGRES_PASSWORD
# docker compose up -d postgres
```

Development only: no database schema, persistence integration or production-ready backup yet. DB is bound to localhost and its volume is persistent; **never run `down -v` before checking backup/recovery needs**.

## Verification

```bash
python3 scripts/verify.py --scope bootstrap    # static manifest, data, spec and secret-like hygiene checks
python3 scripts/verify.py --scope all          # strict, requires every CLI/native runner and lockfile
python3 scripts/verify.py --scope api
python3 scripts/verify.py --scope web
python3 scripts/verify.py --scope desktop     # Windows
python3 scripts/verify.py --scope mobile
```

The bootstrap ZIP does not contain binary dependencies, genuine secrets, downloaded Ollama models or raw client archives.
