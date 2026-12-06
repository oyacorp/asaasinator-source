import groovy.json.JsonSlurper

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// Single branding source for the Android build.
val branding = JsonSlurper().parseText(rootProject.file("shared/branding.json").readText()) as Map<*, *>

android {
    namespace = "app.asaaios"
    compileSdk = 34
    defaultConfig {
        applicationId = "app.asaaios"
        minSdk = 26
        targetSdk = 34
        versionCode = 1
        versionName = "0.1.0"
        buildConfigField("String", "PRODUCT_NAME", "\"${branding["productName"]}\"")
        buildConfigField("String", "OS_NAME", "\"${branding["osName"]}\"")
    }
    // One source tree, two installable builds. The windowing code is identical;
    // only the compile-time EDITION constant and the settings default differ.
    flavorDimensions += "edition"
    productFlavors {
        create("shell") {
            dimension = "edition"
            applicationIdSuffix = ".shell"
            versionNameSuffix = "-shell"
            buildConfigField("String", "EDITION", "\"shell\"")
        }
        create("software") {
            dimension = "edition"
            applicationIdSuffix = ".software"
            versionNameSuffix = "-software"
            buildConfigField("String", "EDITION", "\"software\"")
        }
    }
    applicationVariants.configureEach {
        val edition = productFlavors.first().name
        outputs.configureEach {
            (this as com.android.build.gradle.internal.api.BaseVariantOutputImpl).outputFileName =
                "asaasinator-$edition-${buildType.name}.apk"
        }
    }
    buildFeatures { buildConfig = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    buildTypes {
        release {
            isMinifyEnabled = false
        }
    }
    sourceSets["main"].assets.srcDir(layout.buildDirectory.dir("generated/asa-assets"))
}

dependencies {
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("androidx.webkit:webkit:1.11.0")
    implementation("androidx.security:security-crypto:1.1.0-alpha06")
    implementation("androidx.browser:browser:1.8.0")
}

// Shell + shared files are copied into the APK assets at build time. Nothing is duplicated in git.
// Shell source: ../shared/shell/index.html once the desktop moves to it, else ../wwwroot/index.html.
val syncShell by tasks.registering(Copy::class) {
    val repo = rootProject.file("..")
    val sharedShell = File(repo, "shared/shell/index.html")
    val shellFile = if (sharedShell.exists()) sharedShell else File(repo, "wwwroot/index.html")
    into(layout.buildDirectory.dir("generated/asa-assets"))
    from(shellFile) { into("shell") }
    from(File(repo, "shared")) {
        into("shared")
        exclude("*.md", "shell/**")
    }
}
tasks.matching { it.name.matches(Regex("merge.*Assets")) }.configureEach { dependsOn(syncShell) }
