# Flutter Android field starter

Flutter SDK unavailable during generation, so this directory has a minimal `pubspec.yaml`, Dart UI and widget test but **no generated native Android host**. Run `flutter create --platforms=android .` here, inspect overwrites, `flutter pub get`, `flutter analyze`, `flutter test`; commit generated Android runner and `pubspec.lock`. QR scanner dependency and permissions are intentionally deferred to the accepted field spec.
