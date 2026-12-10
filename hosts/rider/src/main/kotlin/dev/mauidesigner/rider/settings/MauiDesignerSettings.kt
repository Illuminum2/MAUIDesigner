// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import com.intellij.openapi.components.BaseState
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.SimplePersistentStateComponent
import com.intellij.openapi.components.State
import com.intellij.openapi.components.Storage
import com.intellij.openapi.application.PathManager
import com.intellij.openapi.components.service
import com.intellij.openapi.util.SystemInfo
import com.intellij.util.messages.Topic
import com.intellij.util.system.CpuArch
import dev.mauidesigner.rider.updates.DesignerStore
import java.nio.file.Path

@Service(Service.Level.APP)
@State(name = "MauiDesignerSettings", storages = [Storage("mauiDesigner.xml")])
class MauiDesignerSettings : SimplePersistentStateComponent<MauiDesignerSettings.Options>(Options()) {

    class Options : BaseState() {
        /** Designer executable or `.app` bundle; empty = auto-detect. */
        var designerPath by string()

        /** `MauiDesigner.Cli.dll`; empty = auto-detect. */
        var manifestCliPath by string()

        /** `dotnet` executable; empty = PATH or the default install location. */
        var dotnetPath by string()

        /** Checkout of this repository, searched for build outputs of `src/MauiDesigner.App` and `src/MauiDesigner.Cli`. */
        var developmentRoot by string(ToolLocator.DEFAULT_DEVELOPMENT_ROOT)

        /** macOS: bring the companion designer window to the front when its tab is selected. */
        var activateWindowOnSelect by property(true)

        /** Selecting an element in the designer moves the XAML editor's caret to it. */
        var revealSelectionInXaml by property(true)

        /** Moving the XAML editor's caret selects the element under it in the designer. */
        var selectElementAtCaret by property(true)

        /**
         * Mark the designer's binding problems (`designer.diagnostics`) in the XAML editor.
         * Off by default: Rider checks MAUI XAML itself.
         */
        var showBindingProblems by property(false)

        /** Download newer designers from GitHub releases and use them (`updates/DesignerUpdateService`). */
        var updateDesigner by property(true)
    }

    /** Settings | Tools | MAUI Designer was applied ([CHANGED], application message bus). */
    fun interface ChangeListener {
        fun settingsChanged()
    }

    private val locator
        get() = ToolLocator(
            bundled = bundledNative(),
            downloads = if (state.updateDesigner) downloadedDesigners() else null,
            pluginVersion = ToolLocator.PLUGIN_VERSION,
        )

    fun designer(): LocatedTool? = locator.designerExecutable(state.designerPath, state.developmentRoot)

    fun manifestCli(): LocatedTool? = locator.manifestCli(state.manifestCliPath, state.developmentRoot)

    fun dotnet(): LocatedTool? = locator.dotnet(state.dotnetPath)

    /** Resolves a located designer to its executable, extracting the plugin's copy if needed (not on the EDT). */
    fun designerExecutable(tool: LocatedTool): Path? = locator.designerExecutable(tool)

    companion object {
        fun getInstance(): MauiDesignerSettings = service()

        @Topic.AppLevel
        val CHANGED: Topic<ChangeListener> = Topic(ChangeListener::class.java, Topic.BroadcastDirection.NONE)

        private fun bundledNative(): BundledNative {
            // The plugin's jar is <plugin>/lib/<jar>. PluginManagerCore.getPlugin and
            // PluginManager.getPluginByClass are internal API, which the Plugin Verifier rejects.
            val pluginPath = PathManager.getJarPathForClass(MauiDesignerSettings::class.java)
                ?.let { Path.of(it).parent?.parent }
            return BundledNative(
                nativeDir = pluginPath?.resolve("native"),
                cacheRoot = designerCacheRoot(),
                isWindows = SystemInfo.isWindows,
                isArm64 = CpuArch.isArm64(),
            )
        }

        /** Designers downloaded from GitHub releases, beside the extracted bundled ones. */
        fun downloadedDesigners(): DesignerStore = DesignerStore(designerCacheRoot(), SystemInfo.isWindows)

        private fun designerCacheRoot(): Path = PathManager.getSystemDir().resolve("maui-designer").resolve("designer")
    }
}
