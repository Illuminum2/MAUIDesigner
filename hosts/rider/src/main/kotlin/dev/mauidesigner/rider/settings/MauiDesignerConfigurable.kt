// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.fileChooser.FileChooserDescriptorFactory
import com.intellij.openapi.options.BoundConfigurable
import com.intellij.openapi.ui.DialogPanel
import com.intellij.ui.dsl.builder.AlignX
import com.intellij.ui.dsl.builder.bindSelected
import com.intellij.ui.dsl.builder.bindText
import com.intellij.ui.dsl.builder.panel

/** Settings | Tools | MAUI Designer. */
class MauiDesignerConfigurable : BoundConfigurable("MAUI Designer") {

    override fun apply() {
        super.apply()
        ApplicationManager.getApplication().messageBus.syncPublisher(MauiDesignerSettings.CHANGED).settingsChanged()
    }

    override fun createPanel(): DialogPanel {
        val settings = MauiDesignerSettings.getInstance()
        val options = settings.state
        fun resolved(tool: LocatedTool?) =
            if (tool == null) "Currently not found." else "Currently: ${tool.path} (${tool.source})"

        return panel {
            group("Tools") {
                row("Designer executable:") {
                    textFieldWithBrowseButton(FileChooserDescriptorFactory.singleFileOrAppBundle())
                        .bindText({ options.designerPath.orEmpty() }, { options.designerPath = it.trim() })
                        .align(AlignX.FILL)
                        .comment(
                            "An executable or a macOS <code>.app</code> bundle. Empty: " +
                                "<code>${ToolLocator.ENV_DESIGNER}</code>, the newer of the designer bundled with the plugin and one " +
                                "downloaded from GitHub releases, then the development root.<br>" +
                                resolved(settings.designer()),
                        )
                }
                row("Manifest CLI (.dll):") {
                    textFieldWithBrowseButton(FileChooserDescriptorFactory.createSingleFileDescriptor("dll"))
                        .bindText({ options.manifestCliPath.orEmpty() }, { options.manifestCliPath = it.trim() })
                        .align(AlignX.FILL)
                        .comment("<code>MauiDesigner.Cli.dll</code>. Empty: the CLI bundled with the plugin, then the development root.<br>" + resolved(settings.manifestCli()))
                }
                row("dotnet:") {
                    textFieldWithBrowseButton(FileChooserDescriptorFactory.singleFile())
                        .bindText({ options.dotnetPath.orEmpty() }, { options.dotnetPath = it.trim() })
                        .align(AlignX.FILL)
                        .comment("Empty: <code>PATH</code>, then /usr/local/share/dotnet/dotnet.<br>" + resolved(settings.dotnet()))
                }
                row("Development root:") {
                    // Only needed when working on the designer itself, or with a plugin build without a bundled designer.
                    textFieldWithBrowseButton(FileChooserDescriptorFactory.singleDir())
                        .bindText({ options.developmentRoot.orEmpty() }, { options.developmentRoot = it.trim() })
                        .align(AlignX.FILL)
                        .comment(
                            "For development: a checkout of the MAUI Designer repository, searched for " +
                                "<code>src/MauiDesigner.App/bin/*/net10.0-maccatalyst/*/MAUI Designer.app</code> " +
                                "and <code>src/MauiDesigner.Cli/bin/*/net10.0/MauiDesigner.Cli.dll</code>.",
                        )
                }
            }
            group("Navigation") {
                row {
                    checkBox("Show the element selected in the designer in the XAML editor")
                        .bindSelected({ options.revealSelectionInXaml }, { options.revealSelectionInXaml = it })
                }
                row {
                    checkBox("Select the element at the XAML caret in the designer")
                        .bindSelected({ options.selectElementAtCaret }, { options.selectElementAtCaret = it })
                }
            }
            group("Bindings") {
                row {
                    checkBox("Show the designer's binding problems in the XAML editor")
                        .bindSelected({ options.showBindingProblems }, { options.showBindingProblems = it })
                        .comment("Checked against the project's last build. Off by default because Rider checks MAUI XAML itself.")
                }
            }
            designerUpdatesGroup(settings)
            group("macOS") {
                row {
                    checkBox("Bring the designer window to the front when its editor tab is selected")
                        .bindSelected({ options.activateWindowOnSelect }, { options.activateWindowOnSelect = it })
                }
            }
        }
    }
}
