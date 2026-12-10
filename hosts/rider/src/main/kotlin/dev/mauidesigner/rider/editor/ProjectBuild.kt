// SPDX-License-Identifier: GPL-3.0-only
// "Build" for designer.requestBuild (docs/PROTOCOL.md section 8): Rider's own build of the
// project, as Build | Build Project does it, so its errors show in Rider's Build window. When
// Rider cannot run a build (no solution loaded), `dotnet build` builds the project instead.
package dev.mauidesigner.rider.editor

import com.intellij.openapi.progress.ProgressIndicator
import com.intellij.openapi.progress.Task
import com.intellij.openapi.project.Project
import com.jetbrains.rider.build.BuildHost
import com.jetbrains.rider.build.BuildParameters
import com.jetbrains.rider.model.BuildResultKind
import com.jetbrains.rider.model.BuildTarget
import com.jetbrains.rider.model.SilentMode
import dev.mauidesigner.rider.session.ManifestCli
import dev.mauidesigner.rider.settings.MauiDesignerSettings
import java.nio.file.Path

object ProjectBuild {
    /**
     * Builds [projectFile] and calls [done] on the EDT with whether it succeeded and, if not,
     * a short reason. Call on the EDT.
     */
    fun start(project: Project, projectFile: Path, done: (succeeded: Boolean, message: String?) -> Unit) {
        val host = BuildHost.getInstance(project)
        if (host.building.value) {
            done(false, "Rider is already building. Build again when it has finished.")
            return
        }
        // Build | Build Project (with dependencies), without bringing the Build window to the front.
        val parameters = BuildParameters(
            BuildTarget(), listOf(projectFile.toString()), false, SilentMode.Default, false, false, false,
        )
        // Called when the build finishes, or at once with Crashed when Rider cannot build now.
        host.requestBuild(parameters) { kind ->
            EdtExecutor.execute {
                when (kind) {
                    BuildResultKind.Successful, BuildResultKind.HasWarnings -> done(true, null)
                    BuildResultKind.HasErrors -> done(false, "The build failed; see Rider's Build window.")
                    BuildResultKind.Canceled -> done(false, "The build was canceled.")
                    else -> buildWithDotnet(project, projectFile, done)
                }
            }
        }
    }

    private fun buildWithDotnet(project: Project, projectFile: Path, done: (Boolean, String?) -> Unit) {
        val dotnet = MauiDesignerSettings.getInstance().dotnet()
        if (dotnet == null) {
            done(false, "Rider could not build the project, and dotnet was not found (Settings | Tools | MAUI Designer).")
            return
        }
        object : Task.Backgroundable(project, "Building ${projectFile.fileName}", true) {
            private var failure: String? = null

            override fun run(indicator: ProgressIndicator) {
                indicator.isIndeterminate = true
                failure = ManifestCli.dotnetBuild(dotnet.path, projectFile, isCancelled = { indicator.isCanceled })
            }

            override fun onSuccess() = done(failure == null, failure)

            override fun onCancel() = done(false, "The build was canceled.")

            override fun onThrowable(error: Throwable) = done(false, "dotnet build could not run: ${error.message}")
        }.queue()
    }
}
