package com.goldtech.field.goldtech_field

import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel

class MainActivity : FlutterActivity() {
    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        MethodChannel(
            flutterEngine.dartExecutor.binaryMessenger,
            "com.goldtech.field/storage"
        ).setMethodCallHandler { call, result ->
            when (call.method) {
                "getNoBackupFilesDir" -> result.success(applicationContext.noBackupFilesDir.absolutePath)
                else -> result.notImplemented()
            }
        }
    }
}
