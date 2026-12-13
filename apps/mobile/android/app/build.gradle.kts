import java.io.FileInputStream
import java.util.Properties
import org.gradle.api.GradleException

plugins {
    id("com.android.application")
    // The Flutter Gradle Plugin must be applied after the Android and Kotlin Gradle plugins.
    id("dev.flutter.flutter-gradle-plugin")
}

val keystoreProperties = Properties()
val keystorePropertiesFile = rootProject.file("key.properties")
if (keystorePropertiesFile.isFile) {
    FileInputStream(keystorePropertiesFile).use { keystoreProperties.load(it) }
}

fun signingSetting(propName: String, envName: String): String? {
    val fromProp = keystoreProperties.getProperty(propName)?.trim()
    if (!fromProp.isNullOrEmpty()) return fromProp
    val fromEnv = System.getenv(envName)?.trim()
    if (!fromEnv.isNullOrEmpty()) return fromEnv
    return null
}

val releaseStoreFilePath = signingSetting("storeFile", "GOLDTECH_ANDROID_KEYSTORE_PATH")
val releaseStorePassword = signingSetting("storePassword", "GOLDTECH_ANDROID_KEYSTORE_PASSWORD")
val releaseKeyAlias = signingSetting("keyAlias", "GOLDTECH_ANDROID_KEY_ALIAS")
val releaseKeyPassword = signingSetting("keyPassword", "GOLDTECH_ANDROID_KEY_PASSWORD")

val hasReleaseSigning =
    !releaseStoreFilePath.isNullOrEmpty() &&
    !releaseStorePassword.isNullOrEmpty() &&
    !releaseKeyAlias.isNullOrEmpty() &&
    !releaseKeyPassword.isNullOrEmpty() &&
    rootProject.file(releaseStoreFilePath).isFile

val allowExplicitTestSigning =
    (project.findProperty("goldtechAllowTestSigning")?.toString()?.equals("true", ignoreCase = true) == true) ||
    (System.getenv("GOLDTECH_ALLOW_TEST_SIGNING")?.equals("true", ignoreCase = true) == true)

android {
    namespace = "com.goldtech.field.goldtech_field"
    compileSdk = flutter.compileSdkVersion
    ndkVersion = flutter.ndkVersion

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    defaultConfig {
        applicationId = "com.goldtech.field.goldtech_field"
        minSdk = flutter.minSdkVersion
        targetSdk = flutter.targetSdkVersion
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    signingConfigs {
        if (hasReleaseSigning) {
            create("release") {
                storeFile = rootProject.file(releaseStoreFilePath!!)
                storePassword = releaseStorePassword
                keyAlias = releaseKeyAlias
                keyPassword = releaseKeyPassword
            }
        }
    }

    buildTypes {
        release {
            signingConfig = when {
                hasReleaseSigning -> signingConfigs.getByName("release")
                allowExplicitTestSigning -> {
                    logger.warn(
                        "Goldtech Android release build is using explicit test-signing (-PgoldtechAllowTestSigning=true). " +
                        "Output APK is evaluation/test-signed only and must not be labeled production-signed."
                    )
                    signingConfigs.getByName("debug")
                }
                else -> null
            }
        }
    }
}

gradle.taskGraph.whenReady {
    val isReleaseTask = allTasks.any { task ->
        val name = task.name.lowercase()
        name.contains("release") && (name.contains("assemble") || name.contains("bundle") || name.contains("package"))
    }
    if (isReleaseTask && !hasReleaseSigning && !allowExplicitTestSigning) {
        throw GradleException(
            "Android release build refused (F-26 fail-closed signing): supply external release signing " +
            "credentials via apps/mobile/android/key.properties or GOLDTECH_ANDROID_KEYSTORE_* environment " +
            "variables, or explicitly opt into evaluation test signing with -PgoldtechAllowTestSigning=true."
        )
    }
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

flutter {
    source = "../.."
}
