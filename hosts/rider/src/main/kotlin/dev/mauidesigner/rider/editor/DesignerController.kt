// SPDX-License-Identifier: GPL-3.0-only
// The IDE side of one designer tab: startup (manifest CLI, socket, process), document
// wiring, tool-window state and shutdown. Counterpart of hosts/visualstudio/Editor/DesignerPane.cs.
package dev.mauidesigner.rider.editor

import dev.mauidesigner.rider.embed.MacAppActivator
import com.intellij.notification.NotificationType
import com.intellij.openapi.Disposable
import com.intellij.openapi.actionSystem.ActionManager
import com.intellij.openapi.actionSystem.ActionPlaces
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.event.DocumentEvent
import com.intellij.openapi.editor.event.DocumentListener
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.keymap.KeymapManager
import com.intellij.openapi.progress.ProgressIndicator
import com.intellij.openapi.progress.Task
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.util.SystemInfo
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.openapi.wm.ToolWindowManager
import dev.mauidesigner.rider.MauiNotifications
import dev.mauidesigner.rider.embed.IdeKeyStrokes
import dev.mauidesigner.rider.embed.WindowsDesignerEmbedder
import dev.mauidesigner.rider.project.MauiProjectDetector
import dev.mauidesigner.rider.protocol.BindingDiagnostic
import dev.mauidesigner.rider.protocol.HierarchyItem
import dev.mauidesigner.rider.protocol.ProjectInfo
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import dev.mauidesigner.rider.protocol.Symbol
import dev.mauidesigner.rider.protocol.ToolboxItem
import dev.mauidesigner.rider.protocol.UnhandledKey
import dev.mauidesigner.rider.protocol.WrapContainer
import dev.mauidesigner.rider.session.DesignerSession
import dev.mauidesigner.rider.session.DesignerStderr
import dev.mauidesigner.rider.session.DocumentAccess
import dev.mauidesigner.rider.session.ManifestCli
import dev.mauidesigner.rider.session.SessionListener
import dev.mauidesigner.rider.session.SessionState
import dev.mauidesigner.rider.settings.MauiDesignerSettings
import dev.mauidesigner.rider.settings.ToolLocator
import dev.mauidesigner.rider.toolwindow.ToolWindowIds
import dev.mauidesigner.rider.updates.DesignerUpdateService
import java.nio.file.Files
import java.nio.file.InvalidPathException
import java.nio.file.Path
import java.nio.file.Paths

class DesignerController(val project: Project, val file: VirtualFile) : Disposable {

    private val document: Document? = FileDocumentManager.getInstance().getDocument(file)
    private val log = IdeaLog(LOG)

    /** Windows only: the designer window reparented into the tab. */
    private val embedder: WindowsDesignerEmbedder? =
        if (SystemInfo.isWindows) {
            WindowsDesignerEmbedder(::textInputFocused, ::onShortcut).also { Disposer.register(this, it) }
        } else {
            null
        }

    val view = DesignerView(this, embedder?.component)

    @Volatile
    var session: DesignerSession? = null
        private set

    /** Child disposable holding the current session's document and caret listeners. */
    private var sessionDisposable: Disposable? = null
    private var navigator: SourceNavigator? = null
    private var problems: BindingProblemHighlighter? = null
    private var manifestFile: Path? = null
    private var started = false
    private var toolWindowsShown = false
    @Volatile
    private var disposed = false

    val isRunning: Boolean
        get() = session?.state.let { it != null && it != SessionState.EXITED && it != SessionState.CLOSED }

    val isConnected: Boolean get() = session?.state == SessionState.CONNECTED

    // The snapshots of a designer that is no longer running are stale: the tool windows show
    // nothing rather than a tree or properties that can no longer be acted on.
    val selection: SelectionSnapshot? get() = if (isRunning) session?.lastSelection else null

    val hierarchy: List<HierarchyItem> get() = if (isRunning) session?.lastHierarchy.orEmpty() else emptyList()

    val hierarchyWrapContainers: List<WrapContainer>
        get() = if (isRunning) session?.lastHierarchyWrapContainers.orEmpty() else emptyList()

    val toolbox: List<ToolboxItem> get() = if (isRunning) session?.lastToolbox.orEmpty() else emptyList()

    init {
        ApplicationManager.getApplication().messageBus.connect(this)
            .subscribe(MauiDesignerSettings.CHANGED, MauiDesignerSettings.ChangeListener { refreshBindingProblems() })
    }

    fun onSelected() {
        ActiveDesignerService.getInstance(project).setActive(this)
        if (!started) {
            start()
        } else if (!SystemInfo.isWindows && MauiDesignerSettings.getInstance().state.activateWindowOnSelect) {
            showDesignerWindow()
        }
    }

    // ---- Commands from the toolbar and tool windows ---------------------------------

    fun postCommand(command: String) {
        session?.postCommand(command)
    }

    fun showDesignerWindow() {
        val session = session ?: return
        session.activateDesignerWindow()
        session.designerPid?.let(MacAppActivator::activate)
    }

    private fun onShortcut(command: String) {
        ApplicationManager.getApplication().invokeLater {
            val current = session ?: return@invokeLater
            if (!current.textInputFocused) current.postCommand(command)
        }
    }

    fun textInputFocused(): Boolean = session?.textInputFocused == true

    fun restart() {
        stopSession()
        started = false
        view.clearError()
        start()
    }

    // ---- Startup ----------------------------------------------------------------

    private fun start() {
        started = true
        val doc = document
        if (doc == null) {
            view.showError("The XAML file could not be opened as a text document.", settingsLink = false)
            return
        }
        val settings = MauiDesignerSettings.getInstance()
        val designer = settings.designer()
        if (designer == null) {
            val message = "The MAUI Designer was not found: this build of the plugin does not include one for " +
                "this system. Set it in Settings | Tools | MAUI Designer, set MAUI_DESIGNER_NATIVE_PATH, " +
                "or build src/MauiDesigner.App in the development root."
            view.showError(message, settingsLink = true)
            view.setStatus("Designer not found", busy = false)
            MauiNotifications.notify(project, message, NotificationType.ERROR, withSettingsLink = true)
            return
        }

        view.setStatus(if (designer.bundledArchive) "Preparing the designer…" else "Loading project controls…", busy = true)
        object : Task.Backgroundable(project, "Preparing MAUI Designer", true) {
            private var result: ManifestCli.Result? = null
            private var manifest: Path? = null
            /** The designer executable; for the plugin's own copy, once it is unpacked. */
            private var executable: Path? = null
            private var plan: LaunchPlan? = null
            private var projectFile: Path? = null

            override fun run(indicator: ProgressIndicator) {
                indicator.isIndeterminate = true
                projectFile = MauiProjectDetector.findProjectFile(Paths.get(file.path))
                if (designer.bundledArchive) indicator.text = "Unpacking the MAUI Designer…"
                val designerExecutable = settings.designerExecutable(designer)
                    ?: throw IllegalStateException("the MAUI Designer bundled with the plugin is incomplete")
                executable = designerExecutable
                manifest = Files.createTempFile("mauid-manifest-", ".json")
                val computed = computeManifest(indicator, manifest!!)
                result = computed
                plan = resolveHost(indicator, designerExecutable, computed, manifest!!)
            }

            override fun onSuccess() {
                val manifestPath = manifest
                if (disposed) {
                    manifestPath?.let(Files::deleteIfExists)
                    return
                }
                launch(plan!!, doc, result ?: ManifestCli.Result(ManifestCli.emptyManifest(), null), manifestPath, projectFile)
            }

            override fun onThrowable(error: Throwable) {
                LOG.warn("MAUI Designer: preparing the session failed", error)
                if (disposed) return
                val designerExecutable = executable
                if (designerExecutable == null) {
                    val message = "The MAUI Designer could not be prepared: ${error.message}"
                    view.showError(message, settingsLink = true)
                    view.setStatus("Designer not running", busy = false)
                    MauiNotifications.notify(project, message, NotificationType.ERROR, withSettingsLink = true)
                    return
                }
                val message = "Project controls could not be loaded: ${error.message}"
                launch(
                    LaunchPlan(designerExecutable, projectHost = false, hostFailure = null), doc,
                    ManifestCli.Result(ManifestCli.emptyManifest(message), message), manifest, projectFile,
                )
            }
        }.queue()
    }

    /** What to start: the plain designer or a project-specific host (`build-host`, see MauiDesigner.Host ProjectHostBuilder). */
    /** [designer]: the designer [executable] is (or, for a project host, was built from). */
    private data class LaunchPlan(val executable: Path, val projectHost: Boolean, val hostFailure: String?, val designer: Path = executable)

    private fun resolveHost(indicator: ProgressIndicator, designer: Path, manifest: ManifestCli.Result, manifestPath: Path): LaunchPlan {
        val plain = LaunchPlan(designer, projectHost = false, hostFailure = null)
        if (manifest.failure != null || !ManifestCli.needsProjectHost(manifest.manifest)) return plain
        val settings = MauiDesignerSettings.getInstance()
        val cli = settings.manifestCli() ?: return plain
        val dotnet = settings.dotnet() ?: return plain
        indicator.text = "Building the project designer host (the first build can take several minutes)…"
        val host = ManifestCli.buildHost(
            dotnet = dotnet.path,
            dll = cli.path,
            designer = ToolLocator().bundleOrSelf(designer),
            manifestFile = manifestPath,
            platform = ManifestCli.platformArgument(SystemInfo.isWindows),
            isCancelled = { indicator.isCanceled },
        )
        if (host.failure != null) {
            LOG.warn("MAUI Designer: ${host.failure}")
            return plain.copy(hostFailure = host.failure)
        }
        val executable = host.executable?.let { ToolLocator().resolveExecutable(it) }
            ?: return plain.copy(hostFailure = "The project designer host ${host.executable} does not exist.")
        return LaunchPlan(executable, host.usesProjectPackages, null, designer)
    }

    private fun computeManifest(indicator: ProgressIndicator, outFile: Path): ManifestCli.Result {
        val settings = MauiDesignerSettings.getInstance()
        val project = MauiProjectDetector.findProjectFile(Paths.get(file.path))
        val cli = settings.manifestCli()
        val dotnet = settings.dotnet()
        val missing = when {
            project == null -> "No .csproj was found above ${file.path}."
            cli == null -> "The manifest CLI (MauiDesigner.Cli.dll) was not found; build src/MauiDesigner.Cli or set it in Settings | Tools | MAUI Designer."
            dotnet == null -> "dotnet was not found; set it in Settings | Tools | MAUI Designer."
            else -> null
        }
        val result = if (missing != null) {
            ManifestCli.Result(ManifestCli.emptyManifest(missing), missing)
        } else {
            indicator.text = "Reading project controls of ${project!!.fileName}…"
            ManifestCli.run(
                dotnet = dotnet!!.path,
                dll = cli!!.path,
                project = project,
                platform = ManifestCli.platformArgument(SystemInfo.isWindows),
                outFile = outFile,
                isCancelled = { indicator.isCanceled },
            )
        }
        if (result.failure != null || !Files.isRegularFile(outFile) || Files.size(outFile) == 0L) {
            ManifestCli.write(result.manifest, outFile)
        }
        return result
    }

    private fun launch(plan: LaunchPlan, doc: Document, manifest: ManifestCli.Result, manifestPath: Path?, projectFile: Path? = null) {
        val executable = plan.executable
        manifestFile = manifestPath
        result(manifest)
        plan.hostFailure?.let { failure ->
            view.showError(
                "$failure\nThe designer starts without the project's packages, so third-party controls may not render.",
                settingsLink = false,
            )
            MauiNotifications.notify(project, failure, NotificationType.WARNING, withSettingsLink = false)
        }

        val navigator = SourceNavigator(project, file, doc)
        this.navigator = navigator
        val problems = BindingProblemHighlighter(project, doc)
        this.problems = problems
        val documentAccess = IdeDocumentAccess(project, doc)
        val newSession = DesignerSession(
            xamlPath = file.path,
            // The caret moves when a designer edit is applied; that is not the user navigating.
            document = object : DocumentAccess by documentAccess {
                override fun replaceText(text: String) = navigator.withoutCaretEvents { documentAccess.replaceText(text) }
            },
            ui = EdtExecutor,
            scheduler = AppScheduler,
            listener = Listener(),
            log = log,
        )
        newSession.manifests = manifest.manifest
        // The designer finds the project's build output (obj/) itself and watches it for rebuilds.
        newSession.projectInfo = projectFile?.let { ProjectInfo(it.toString()) }
        session = newSession

        val disposable = Disposer.newDisposable(this, "MAUI Designer session")
        sessionDisposable = disposable
        doc.addDocumentListener(object : DocumentListener {
            override fun documentChanged(event: DocumentEvent) {
                if (ApplicationManager.getApplication().isDispatchThread) {
                    newSession.onHostDocumentChanged()
                } else {
                    EdtExecutor.execute { newSession.onHostDocumentChanged() }
                }
                // The marks refer to the text the designer analysed: drop them once it changes.
                if (problems.isShowing) EdtExecutor.execute { refreshBindingProblems() }
            }
        }, disposable)
        navigator.listenToCaret(disposable, newSession::onCaretMoved)

        try {
            view.setStatus("Starting the designer…", busy = true)
            newSession.startServer()
            val process = newSession.launch(executable, manifestPath, plan.projectHost)
            DesignerUpdateService.getInstance().designerStarted(project, plan.designer, process.process)
            view.setStatus(
                if (SystemInfo.isWindows) "Waiting for the designer…" else "Waiting for the designer window…",
                busy = true,
            )
            embedder?.attach(process.pid) { problem -> view.showError(problem, settingsLink = false) }
        } catch (e: Exception) {
            LOG.warn("MAUI Designer: could not start $executable", e)
            val message = "The MAUI Designer could not start ($executable): ${e.message}"
            view.showError(message, settingsLink = true)
            view.setStatus("Designer not running", busy = false)
            MauiNotifications.notify(project, message, NotificationType.ERROR, withSettingsLink = true)
        }
        view.refreshToolbar()
    }

    private fun result(manifest: ManifestCli.Result) {
        manifest.diagnostics.forEach { LOG.info("MAUI Designer: project controls: $it") }
        manifest.failure?.let { failure ->
            view.showError("$failure The designer starts with the built-in MAUI controls only.", settingsLink = true)
            MauiNotifications.notify(project, failure, NotificationType.WARNING, withSettingsLink = true)
        }
    }

    private inner class Listener : SessionListener {
        override fun stateChanged(state: SessionState, detail: String?) {
            if (disposed) return
            when (state) {
                SessionState.STARTING -> view.setStatus("Starting the designer…", busy = true)
                SessionState.WAITING_FOR_DESIGNER -> view.setStatus("Waiting for the designer to connect…", busy = true)
                SessionState.CONNECTED -> view.setStatus(
                    if (SystemInfo.isWindows) "Connected" else "Connected — the designer runs in its own window",
                    busy = false,
                )
                SessionState.RECONNECTING -> view.setStatus("The designer disconnected. Reconnecting…", busy = true)
                SessionState.EXITED -> {
                    view.setStatus("The designer is not running.", busy = false)
                    refreshBindingProblems()
                }
                SessionState.CLOSED -> Unit
            }
            view.refreshToolbar()
            ActiveDesignerService.getInstance(project).changed(this@DesignerController)
        }

        override fun toolboxChanged(items: List<ToolboxItem>) {
            if (!toolWindowsShown && items.isNotEmpty()) {
                toolWindowsShown = true
                showToolWindows()
            }
            ActiveDesignerService.getInstance(project).changed(this@DesignerController)
        }

        override fun selectionChanged(selection: SelectionSnapshot) {
            view.refreshToolbar()
            ActiveDesignerService.getInstance(project).changed(this@DesignerController)
        }

        override fun hierarchyChanged(items: List<HierarchyItem>) {
            ActiveDesignerService.getInstance(project).changed(this@DesignerController)
        }

        override fun designerError(message: String) {
            view.showError(message, settingsLink = false)
        }

        override fun commandFailed(command: String, message: String) {
            if (disposed) return
            // A balloon, since the user is working in the designer (its own window on
            // macOS) or a tool window, not looking at the tab's error panel.
            MauiNotifications.notify(project, message, NotificationType.ERROR, withSettingsLink = false)
        }

        override fun revealSource(start: Int, end: Int) {
            if (disposed) return
            // On Windows the designer is embedded in its tab, so stay there; on macOS it is
            // a separate window and the tab only shows status, so show the XAML instead.
            navigator?.reveal(start, end, showTextEditor = !SystemInfo.isWindows)
        }

        override fun buildRequested(projectFile: String) {
            if (disposed) return
            val requester = session ?: return
            val path = try {
                Paths.get(projectFile)
            } catch (e: InvalidPathException) {
                requester.reportBuildFinished(projectFile, false, "Not a project path: ${e.message}")
                return
            }
            ProjectBuild.start(project, path) { succeeded, message ->
                requester.reportBuildFinished(projectFile, succeeded, message)
            }
        }

        override fun revealSymbol(symbol: Symbol) {
            if (disposed) return
            val projectDirectory = session?.projectInfo?.projectFile?.let { Paths.get(it).parent }
                ?: file.parent?.let { Paths.get(it.path) }
            SymbolNavigator.reveal(project, symbol, projectDirectory, this@DesignerController)
        }

        override fun diagnosticsChanged(items: List<BindingDiagnostic>) {
            if (!disposed) refreshBindingProblems()
        }

        // Keys typed into the embedded designer go to the designer process, never through the
        // keymap, so the designer hands back those it does not use (Ctrl+S, Shift+F10). The first
        // action bound to the key that is enabled for this tab runs, as the keymap would pick it.
        override fun unhandledKey(key: UnhandledKey) {
            if (disposed) return
            val stroke = IdeKeyStrokes.of(key) ?: return
            val actions = ActionManager.getInstance()
            for (id in KeymapManager.getInstance().activeKeymap.getActionIds(stroke)) {
                val action = actions.getAction(id) ?: continue
                val run = actions.tryToExecute(action, null, view.component, ActionPlaces.KEYBOARD_SHORTCUT, true)
                if (!run.isRejected) return
            }
        }

        override fun processExited(exitCode: Int, stderrTail: List<String>) {
            if (disposed) return
            // Closing the designer window (or quitting it) is not an error.
            if (exitCode == 0) {
                view.setStatus("The designer window was closed.", busy = false)
                return
            }
            val tail = DesignerStderr.summary(stderrTail)
            view.showError(
                DesignerStderr.exitMessage(exitCode) +
                    if (tail.isEmpty()) "" else "\nLast output:\n" + tail.joinToString("\n"),
                settingsLink = false,
            )
        }
    }

    /** Shows the session's latest binding problems if the setting is on and they still fit the text, else none. */
    private fun refreshBindingProblems() {
        val highlighter = problems ?: return
        val current = session
        val doc = document
        if (current == null || doc == null || !isRunning || !MauiDesignerSettings.getInstance().state.showBindingProblems) {
            highlighter.clear()
            return
        }
        highlighter.show(
            BindingProblems.select(current.lastDiagnostics, current.lastDiagnosticsXaml, current.sync.currentXaml, doc.immutableCharSequence),
        )
    }

    private fun showToolWindows() {
        val manager = ToolWindowManager.getInstance(project)
        listOf(ToolWindowIds.TOOLBOX, ToolWindowIds.HIERARCHY, ToolWindowIds.PROPERTIES).forEach { id ->
            manager.getToolWindow(id)?.show()
        }
    }

    // ---- Shutdown -----------------------------------------------------------------

    private fun stopSession() {
        embedder?.detach()
        sessionDisposable?.let(Disposer::dispose)
        sessionDisposable = null
        navigator?.clearHighlight()
        navigator = null
        problems?.clear()
        problems = null
        session?.close(CLOSE_TIMEOUT_MILLIS)
        session = null
        manifestFile?.let { try { Files.deleteIfExists(it) } catch (_: Exception) { } }
        manifestFile = null
    }

    override fun dispose() {
        disposed = true
        ActiveDesignerService.getInstance(project).clear(this)
        stopSession()
    }

    companion object {
        private val LOG = Logger.getInstance(DesignerController::class.java)
        const val CLOSE_TIMEOUT_MILLIS = 3000L
    }
}
