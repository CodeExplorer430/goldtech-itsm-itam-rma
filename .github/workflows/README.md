# CI rollout notes

Active: bootstrap structural validation and .NET API/WPF compile jobs. These jobs are **unverified here** and must be reviewed against live GitHub Actions outputs. The actions use moving major tags as a deliberate initial bootstrap compromise; pin verified immutable SHAs before production.

Web and mobile build jobs are intentionally not enabled: this bundle cannot fetch dependencies, so no trustworthy lockfiles or generated Android runner can be included. First run `npm install` and commit generated `package-lock.json`; on a machine with Flutter SDK run `flutter create --platforms=android .` from `apps/mobile`, then `flutter pub get` and commit `pubspec.lock` plus Android runner. Add `npm ci && npm run check` and `flutter analyze && flutter test` to CI after these steps. Add API integration tests with real Postgres and migration checks before calling CI complete.
