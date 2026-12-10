// SPDX-License-Identifier: GPL-3.0-only
import java.util.Properties

plugins {
    id("org.jetbrains.kotlin.jvm") version "2.4.21"
    id("org.jetbrains.intellij.platform") version "2.20.1"
}

group = "dev.mauidesigner"
version = providers.gradleProperty("pluginVersion").get()

// Rider 2026.2 ships class files for Java 25, so the compiler needs a JDK 25 toolchain
// (Gradle itself may run on JDK 21). Rider 2026.2 runs on JBR 25, so Java 25 bytecode is fine.
kotlin {
    jvmToolchain(25)
    compilerOptions {
        allWarningsAsErrors = true
        // Do not generate DefaultImpls bridges for platform interfaces (ToolWindowFactory, ...).
        freeCompilerArgs.add("-jvm-default=no-compatibility")
    }
}

repositories {
    mavenCentral()
    intellijPlatform {
        defaultRepositories()
    }
}

val riderLocalPath: String = providers.gradleProperty("riderLocalPath").getOrElse("/Applications/Rider.app")
val riderVersion: String = providers.gradleProperty("riderVersion").getOrElse("2026.2.1")
val localRider = file(riderLocalPath).takeIf { it.exists() }

dependencies {
    intellijPlatform {
        if (localRider != null) {
            local(localRider.path)
        } else {
            rider(riderVersion)
        }
    }

    testImplementation(platform("org.junit:junit-bom:5.13.4"))
    testImplementation("org.junit.jupiter:junit-jupiter")
    testRuntimeOnly("org.junit.platform:junit-platform-launcher")
    // The platform's test runtime expects JUnit 4 on the classpath.
    testRuntimeOnly("junit:junit:4.13.2")
}

intellijPlatform {
    buildSearchableOptions = false
    instrumentCode = false

    pluginConfiguration {
        id = "dev.mauidesigner"
        name = "MAUI Designer"
        version = project.version.toString()
        ideaVersion {
            sinceBuild = "262"
            untilBuild = provider { null }
        }
    }

    pluginVerification {
        ides {
            if (localRider != null) local(localRider) else create("RD", riderVersion)
        }
    }
}

// The repository checkout this plugin is built from. The settings offer it as the default
// development root, where the designer and CLI build outputs are looked up.
// The plugin version: the designers bundled with -PnativeDist have it, and the designer
// updater compares releases with it (ToolLocator.PLUGIN_VERSION).
val buildInfoDirectory = layout.buildDirectory.dir("generated/buildInfo")
val writeBuildInfo by tasks.registering {
    val developmentRoot = rootProject.projectDir.resolve("../..").canonicalPath
    val pluginVersion = project.version.toString()
    inputs.property("developmentRoot", developmentRoot)
    inputs.property("version", pluginVersion)
    outputs.dir(buildInfoDirectory)
    doLast {
        val file = buildInfoDirectory.get().file("maui-designer-build.properties").asFile
        file.writer().use { writer ->
            Properties().apply {
                setProperty("developmentRoot", developmentRoot)
                setProperty("version", pluginVersion)
            }.store(writer, null)
        }
    }
}
sourceSets.main { resources.srcDir(writeBuildInfo) }

// -PnativeDist=<dir> ships the designer and manifest CLI that tools/build-native.sh builds
// into <dir> as the plugin's `native` folder, so an installed plugin needs no checkout
// (see BundledNative.kt). Without it the plugin looks for them in a development root.
val nativeDist = providers.gradleProperty("nativeDist").map { file(it) }
// Every sandbox: buildPlugin's and runIde's (prepareSandbox_runIde).
tasks.withType<org.jetbrains.intellij.platform.gradle.tasks.PrepareSandboxTask>().configureEach {
    if (nativeDist.isPresent) {
        val dist = nativeDist.get()
        doFirst {
            require(dist.resolve("cli/MauiDesigner.Cli.dll").isFile) { "$dist has no cli/MauiDesigner.Cli.dll; run tools/build-native.sh" }
            require(dist.listFiles().orEmpty().any { it.name.startsWith("designer-") && it.name.endsWith(".zip") }) {
                "$dist has no designer-<rid>.zip; run tools/build-native.sh"
            }
        }
        from(dist) { into(pluginName.map { "$it/native" }) }
    }
}

// ./gradlew runIde -PrunIdeOpen=../../samples/SampleApp opens a solution or folder in the sandbox IDE.
tasks.runIde {
    providers.gradleProperty("runIdeOpen").orNull?.let { args(file(it).canonicalPath) }
}

tasks.test {
    useJUnitPlatform()
    // Golden protocol messages shared with the .NET tests.
    val protocolFixtures = rootProject.projectDir.resolve("../../docs/protocol-fixtures").canonicalFile
    inputs.dir(protocolFixtures)
    systemProperty("mauiDesigner.protocolFixtures", protocolFixtures.path)
    testLogging {
        events("passed", "skipped", "failed")
        exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL
    }
}
