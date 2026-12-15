plugins {
    id("com.android.application")
    id("kotlin-android")
    id("dev.flutter.flutter-gradle-plugin")
    id("com.google.gms.google-services")
}

import java.util.Properties
import java.io.FileInputStream
import java.util.Base64

// Huawei AppGallery build: `flutter build apk --release --dart-define=STORE=huawei` also builds
// in Huawei Push Kit, for Huawei phones without Google services. Every other build (Play Store,
// debug) has no Huawei code at all, because Google Play rejects apps that carry Huawei's SDK.
// Flutter hands dart-defines to Gradle as base64 strings in the "dart-defines" property.
val dartDefines: List<String> = (findProperty("dart-defines") as String?)
    ?.split(",")
    ?.mapNotNull { runCatching { Base64.getDecoder().decode(it).decodeToString() }.getOrNull() }
    ?: emptyList()
val huaweiBuild = "STORE=huawei" in dartDefines
if (huaweiBuild && !file("src/hms/assets/agconnect-services.json").exists()) {
    throw GradleException(
        "The Huawei build needs android/app/src/hms/assets/agconnect-services.json " +
            "(AppGallery Connect → Project settings → App information → agconnect-services.json)."
    )
}

if (huaweiBuild) {
    repositories {
        maven { url = uri("https://developer.huawei.com/repo/") }
    }
}

val keystoreProperties = Properties()
val keystorePropertiesFile = rootProject.file("key.properties")
if (keystorePropertiesFile.exists()) {
    keystoreProperties.load(FileInputStream(keystorePropertiesFile))
}

android {
    namespace = "com.spazasure.spazasure_app"
    compileSdk = flutter.compileSdkVersion
    ndkVersion = "27.1.12297006"

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = JavaVersion.VERSION_17.toString()
    }

    sourceSets["main"].java.srcDir(if (huaweiBuild) "src/hms/kotlin" else "src/nohms/kotlin")
    if (huaweiBuild) sourceSets["main"].assets.srcDir("src/hms/assets")

    defaultConfig {
        applicationId = "com.spazasure.spazasure_app"
        minSdk = flutter.minSdkVersion
        targetSdk = flutter.targetSdkVersion
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    // Only wire up real release signing when key.properties + keystore actually exist
    // (e.g. on a dev machine that created one locally, or in CI where the workflow
    // writes key.properties from secrets). Otherwise release builds fall back to the
    // debug signing config, so `flutter build apk --release` works out of the box on
    // any machine for local testing — it just won't be Play Store-signed.
    val hasReleaseSigning = keystorePropertiesFile.exists() &&
        keystoreProperties.getProperty("storeFile") != null &&
        rootProject.file(keystoreProperties.getProperty("storeFile")).exists()

    if (hasReleaseSigning) {
        signingConfigs {
            create("release") {
                keyAlias = keystoreProperties.getProperty("keyAlias")
                keyPassword = keystoreProperties.getProperty("keyPassword")
                storeFile = file("${rootProject.projectDir}/${keystoreProperties.getProperty("storeFile")}")
                storePassword = keystoreProperties.getProperty("storePassword")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = if (hasReleaseSigning) {
                signingConfigs.getByName("release")
            } else {
                signingConfigs.getByName("debug")
            }
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            if (huaweiBuild) proguardFiles("proguard-hms.pro")
        }
    }
}

flutter {
    source = "../.."
}

dependencies {
    if (huaweiBuild) implementation("com.huawei.hms:push:6.13.0.302")
}
