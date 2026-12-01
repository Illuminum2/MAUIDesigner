// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import com.intellij.openapi.components.BaseState
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.SimplePersistentStateComponent
import com.intellij.openapi.components.State
import com.intellij.openapi.components.Storage
import com.intellij.openapi.components.service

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
    }

    private val locator get() = ToolLocator()

    fun designer(): LocatedTool? = locator.designerExecutable(state.designerPath, state.developmentRoot)

    fun manifestCli(): LocatedTool? = locator.manifestCli(state.manifestCliPath, state.developmentRoot)

    fun dotnet(): LocatedTool? = locator.dotnet(state.dotnetPath)

    companion object {
        fun getInstance(): MauiDesignerSettings = service()
    }
}
