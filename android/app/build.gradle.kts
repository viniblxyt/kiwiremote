plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

val buildNumber = (System.getenv("GITHUB_RUN_NUMBER") ?: "1").toInt()

android {
    namespace = "com.kiwiremote.app"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.kiwiremote.app"
        minSdk = 30
        targetSdk = 35
        versionCode = buildNumber
        versionName = "1.0.$buildNumber"
    }

    signingConfigs {
        create("release") {
            // Chave própria do KiwiRemote (repositório privado). Mesma chave sempre, para as atualizações instalarem por cima.
            storeFile = file("kiwiremote.keystore")
            storePassword = "kiwiremote-star"
            keyAlias = "kiwiremote"
            keyPassword = "kiwiremote-star"
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("release")
        }
        debug {
            signingConfig = signingConfigs.getByName("release")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    lint {
        checkReleaseBuilds = false
        abortOnError = false
    }
}
