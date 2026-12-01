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
        id = "dev.mauidesigner.rider"
        name = "MAUI Designer"
        version = project.version.toString()
        ideaVersion {
            sinceBuild = "262"
            untilBuild = provider { null }
        }
    }

    pluginVerification {
        // The required plugin id `dev.mauidesigner.rider` contains the product name, which the
        // Marketplace rules flag; this plugin is installed from disk, so the rule is muted.
        freeArgs = listOf("-mute", "TemplateWordInPluginId")
        ides {
            if (localRider != null) local(localRider) else create("RD", riderVersion)
        }
    }
}

// The repository checkout this plugin is built from. The settings offer it as the default
// development root, where the designer and CLI build outputs are looked up.
val buildInfoDirectory = layout.buildDirectory.dir("generated/buildInfo")
val writeBuildInfo by tasks.registering {
    val developmentRoot = rootProject.projectDir.resolve("../..").canonicalPath
    inputs.property("developmentRoot", developmentRoot)
    outputs.dir(buildInfoDirectory)
    doLast {
        val file = buildInfoDirectory.get().file("maui-designer-build.properties").asFile
        file.writer().use { writer ->
            Properties().apply { setProperty("developmentRoot", developmentRoot) }.store(writer, null)
        }
    }
}
sourceSets.main { resources.srcDir(writeBuildInfo) }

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
