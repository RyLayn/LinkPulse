import groovy.json.JsonSlurper
import java.text.Normalizer
import java.util.Properties
import java.util.zip.GZIPInputStream

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

// Misma versión que la aplicación de Windows.
val appVersion = providers.gradleProperty("appVersion").orNull ?: Regex("<Version>(.+?)</Version>").find(rootDir.resolve("../Directory.Build.props").readText())!!.groupValues[1]
val (major, minor, patch) = appVersion.split(".").map(String::toInt)
// El SDK de Discord no se puede redistribuir en el código: si falta, la app se compila solo con el control del PC.
val discordSdk = file("libs/discord_partner_sdk.aar")
// Desde este día la app pide a Nintendo solo lo que haya cambiado.
val catalogDate = GZIPInputStream(rootDir.resolve("../data/catalog.json.gz").inputStream()).use { Regex("\"version\":\"(\\d{4}-\\d{2}-\\d{2})\"").find(String(it.readNBytes(200)))!!.groupValues[1] }
// La clave de firma vive fuera del proyecto para que no se comparta por error.
val signingDir = File(System.getProperty("user.home"), ".switch2presence")
// Las condiciones de Discord no permiten incluir el Application ID en código abierto. Sin él, la app se compila solo con el control del PC.
val discordAppId = signingDir.resolve("discord-app-id.txt").takeIf { it.exists() }?.readText()?.trim()?.toLongOrNull() ?: 0L
val signing = signingDir.resolve("firma.properties").takeIf { it.exists() }?.let { f -> Properties().apply { f.inputStream().use(::load) } }

android {
    namespace = "com.switch2presence.mobile"
    compileSdk { version = release(37) { minorApiLevel = 2 } }
    ndkVersion = "29.0.14206865"
    defaultConfig {
        applicationId = "com.switch2presence.mobile"
        minSdk = 26
        targetSdk = 36
        versionCode = major * 10000 + minor * 100 + patch
        versionName = appVersion
        manifestPlaceholders["discordAppId"] = discordAppId.toString()
        buildConfigField("boolean", "DISCORD_SDK", (discordSdk.exists() && discordAppId != 0L).toString())
        buildConfigField("String", "CATALOG_DATE", "\"$catalogDate\"")
        buildConfigField("long", "DISCORD_APP_ID", "${discordAppId}L")
        // Móviles reales; -Pemulador añade la arquitectura del móvil virtual para las pruebas.
        ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a"); if (providers.gradleProperty("emulador").isPresent) abiFilters += "x86_64" }
        if (discordSdk.exists()) externalNativeBuild { cmake { cppFlags += "-std=c++20" } }
    }
    if (discordSdk.exists()) {
        externalNativeBuild { cmake { path = file("src/main/cpp/CMakeLists.txt"); version = "4.1.2" } }
        buildFeatures.prefab = true
    }
    signingConfigs {
        if (signing != null) create("propia") {
            storeFile = signingDir.resolve(signing.getProperty("archivo"))
            storePassword = signing.getProperty("clave")
            keyAlias = signing.getProperty("alias")
            keyPassword = signing.getProperty("clave")
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("propia")
        }
    }
    buildFeatures { compose = true; buildConfig = true }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    androidResources { localeFilters += "es" }
    packaging { jniLibs.useLegacyPackaging = true; resources.excludes += "/META-INF/{AL2.0,LGPL2.1}" }
}

// El catálogo es el del PC, ya ordenado y con las claves de búsqueda calculadas: el móvil solo tiene que leerlo.
abstract class PrepareCatalog : DefaultTask() {
    @get:InputFile abstract val source: RegularFileProperty
    @get:OutputFile abstract val target: RegularFileProperty

    /** Debe dar lo mismo que normalize() de la app; lo comprueba ModelTest con todo el catálogo. */
    private fun key(text: String): String {
        val sb = StringBuilder(text.length)
        var space = false
        for (ch in Normalizer.normalize(text, Normalizer.Form.NFD)) {
            if (Character.getType(ch) == Character.NON_SPACING_MARK.toInt() || ch in "'’™®") continue
            if (ch.isLetterOrDigit()) { if (space && sb.isNotEmpty()) sb.append(' '); sb.append(ch.lowercaseChar()); space = false } else space = true
        }
        return sb.toString()
    }

    @TaskAction fun run() {
        @Suppress("UNCHECKED_CAST")
        val games = GZIPInputStream(source.get().asFile.inputStream()).reader().use { JsonSlurper().parse(it) as Map<String, Any?> }["games"] as List<Map<String, Any?>>
        fun Any?.clean() = this?.toString().orEmpty().replace(Regex("[\\t\\r\\n]+"), " ")
        target.get().asFile.apply { parentFile.mkdirs() }.writeText(games.map { it to key(it["t"].clean()) }.sortedBy { it.second }.joinToString("\n") { (g, k) ->
            listOf("i", "p", "t").map { g[it].clean() }.plus(k).plus(listOf("c", "a", "b", "r").map { g[it].clean() }).joinToString("\t")
        })
    }
}
val prepareCatalog = tasks.register<PrepareCatalog>("prepararCatalogo") {
    source = rootDir.resolve("../data/catalog.json.gz")
    target = layout.projectDirectory.file("src/main/assets/catalogo.txt")
}
tasks.named("preBuild") { dependsOn(prepareCatalog) }

dependencies {
    implementation(platform("androidx.compose:compose-bom:2026.12.00"))
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.activity:activity-compose:1.13.1")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.11.1")
    implementation("io.coil-kt.coil3:coil-compose:3.7.0")
    implementation("io.coil-kt.coil3:coil-network-okhttp:3.7.0")
    implementation("com.journeyapps:zxing-android-embedded:4.3.0")
    implementation("androidx.browser:browser:1.10.0")
    if (discordSdk.exists()) implementation(files(discordSdk))
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517")
}
