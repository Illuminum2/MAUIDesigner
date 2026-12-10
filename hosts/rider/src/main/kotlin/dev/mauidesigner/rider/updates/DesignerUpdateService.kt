// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import com.intellij.ide.BrowserUtil
import com.intellij.notification.NotificationAction
import com.intellij.notification.NotificationGroupManager
import com.intellij.notification.NotificationType
import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.ModalityState
import com.intellij.openapi.components.BaseState
import com.intellij.openapi.components.RoamingType
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.SimplePersistentStateComponent
import com.intellij.openapi.components.State
import com.intellij.openapi.components.Storage
import com.intellij.openapi.components.service
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.ide.CopyPasteManager
import com.intellij.openapi.progress.ProgressIndicator
import com.intellij.openapi.progress.Task
import com.intellij.openapi.project.Project
import com.intellij.openapi.project.ProjectManager
import com.intellij.openapi.startup.ProjectActivity
import com.intellij.openapi.updateSettings.impl.UpdateSettings
import com.intellij.openapi.util.SystemInfo
import com.intellij.util.concurrency.AppExecutorUtil
import dev.mauidesigner.rider.editor.MauiDesignerFileEditor
import dev.mauidesigner.rider.settings.MauiDesignerSettings
import dev.mauidesigner.rider.settings.ToolLocator
import java.awt.datatransfer.StringSelection
import java.net.URI
import java.nio.file.Path
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Keeps the plugin's designer up to date from GitHub releases (docs/RELEASES.md, "Designer
 * inside Rider"): at most once a day, in a background task, [DesignerUpdater] downloads a
 * newer designer into [MauiDesignerSettings.downloadedDesigners]; [ToolLocator] uses it from
 * the next designer start. Running designers are never touched: the folders they run from
 * are kept until they exit.
 */
@Service(Service.Level.APP)
@State(name = "MauiDesignerUpdates", storages = [Storage(value = "mauiDesignerUpdates.xml", roamingType = RoamingType.DISABLED)])
class DesignerUpdateService : SimplePersistentStateComponent<DesignerUpdateService.UpdateState>(UpdateState()), Disposable {

    class UpdateState : BaseState() {
        /** When the last check started (epoch milliseconds), successful or not. */
        var lastCheck by property(0L)

        /** The `ETag` of the last `releases/latest` answer that was fully handled. */
        var etag by string()

        /** What the last check found, for the settings page. */
        var lastResult by string()

        /** The one-time hint about the plugin's own update repository was shown. */
        var repositoryHintShown by property(false)
    }

    private val checking = AtomicBoolean(false)
    private val started = AtomicBoolean(false)
    private var schedule: ScheduledFuture<*>? = null

    /** Designers this IDE started from a download folder, so pruning leaves those folders alone. */
    private val running = ConcurrentHashMap<ProcessHandle, Path>()

    /** Starts the periodic check (once per IDE run). */
    fun start() {
        if (!started.compareAndSet(false, true)) return
        schedule = AppExecutorUtil.getAppScheduledExecutorService()
            .scheduleWithFixedDelay(::checkIfDue, 1, 60, TimeUnit.MINUTES)
    }

    /** Checks when the setting is on and the last check is a day old. */
    fun checkIfDue() {
        if (!MauiDesignerSettings.getInstance().state.updateDesigner) return
        if (System.currentTimeMillis() - state.lastCheck < CHECK_INTERVAL_MILLIS) return
        ApplicationManager.getApplication().invokeLater({ runCheck(null) }, ModalityState.nonModal())
    }

    /** "Check now" in the settings: checks regardless of the last check; [done] gets the result text (on the EDT). */
    fun checkNow(done: (String) -> Unit) = runCheck(done)

    private fun runCheck(done: ((String) -> Unit)?) {
        if (!checking.compareAndSet(false, true)) {
            done?.invoke("A check is already running.")
            return
        }
        object : Task.Backgroundable(null, "Checking for MAUI Designer updates", true) {
            @Volatile
            private var text = "The check was cancelled."

            override fun run(indicator: ProgressIndicator) {
                indicator.isIndeterminate = false
                state.lastCheck = System.currentTimeMillis()
                val outcome = updater().check(state.etag, IndicatorProgress(indicator))
                state.etag = outcome.etag
                text = handle(outcome.result)
                state.lastResult = text
            }

            // Also after a cancellation or an error, and when run() never started.
            override fun onFinished() {
                checking.set(false)
                if (done != null) ApplicationManager.getApplication().invokeLater({ done(text) }, ModalityState.any())
            }
        }.queue()
    }

    private fun handle(result: UpdateResult): String = when (result) {
        is UpdateResult.UpToDate -> result.latest?.let { "Up to date (latest release: $it)." } ?: "Up to date."
        is UpdateResult.Skipped -> result.reason.also { LOG.info("MAUI Designer update: $it") }
        is UpdateResult.Failed -> "The check failed: ${result.message}".also { LOG.info("MAUI Designer update: $it") }
        is UpdateResult.Installed -> {
            val version = result.designer.version
            LOG.info("MAUI Designer update: installed $version in ${result.designer.directory}")
            MauiDesignerSettings.downloadedDesigners().pruneAfterInstall(version, inUse())
            notifyInstalled(version, result.releaseNotesUrl)
            "MAUI Designer $version was downloaded. Designers use it from their next start."
        }
    }

    private fun notifyInstalled(version: SemVer, releaseNotesUrl: String?) {
        val notification = NotificationGroupManager.getInstance().getNotificationGroup(GROUP).createNotification(
            "MAUI Designer $version",
            "A new designer was downloaded. Designers started from now on use it; running ones keep their version.",
            NotificationType.INFORMATION,
        )
        if (openDesigners().any { it.controller.isRunning }) {
            notification.addAction(NotificationAction.createSimpleExpiring("Restart designers") {
                openDesigners().filter { it.controller.isRunning }.forEach { it.controller.restart() }
            })
        }
        releaseNotesUrl?.let { url -> notification.addAction(NotificationAction.createSimple("Release notes") { BrowserUtil.browse(url) }) }
        notification.notify(null)
    }

    private fun openDesigners(): List<MauiDesignerFileEditor> =
        ProjectManager.getInstance().openProjects.filter { !it.isDisposed }.flatMap { project ->
            FileEditorManager.getInstance(project).allEditors.filterIsInstance<MauiDesignerFileEditor>()
        }

    /**
     * A designer started from [designer] (its own executable, not a project host built from it).
     * Downloads it makes obsolete are removed, except folders a running designer uses.
     */
    fun designerStarted(project: Project, designer: Path, process: Process) {
        ApplicationManager.getApplication().executeOnPooledThread {
            val store = MauiDesignerSettings.downloadedDesigners()
            val download = store.designerContaining(designer)
            download?.let { (_, directory) -> running[process.toHandle()] = directory }
            store.pruneAfterStart(download?.first, ToolLocator.PLUGIN_VERSION?.takeUnless { it.isDevelopmentBuild }, inUse())
        }
        showRepositoryHint(project)
    }

    private fun inUse(): Set<Path> {
        running.keys.filterNot { it.isAlive }.forEach(running::remove)
        return running.values.toSet()
    }

    /** Once: how to get plugin updates through Rider's own updater, unless that is set up already. */
    private fun showRepositoryHint(project: Project) {
        if (state.repositoryHintShown) return
        val version = ToolLocator.PLUGIN_VERSION
        if (version == null || version.isDevelopmentBuild) return
        state.repositoryHintShown = true
        if (UpdateSettings.getInstance().storedPluginHosts.any { it.trim() == PLUGIN_REPOSITORY_URL }) return
        NotificationGroupManager.getInstance().getNotificationGroup(GROUP).createNotification(
            "MAUI Designer plugin updates",
            "Rider updates this plugin once its release repository is added under " +
                "Settings | Plugins | ⚙ | Manage Plugin Repositories:<br><code>$PLUGIN_REPOSITORY_URL</code>",
            NotificationType.INFORMATION,
        ).addAction(NotificationAction.createSimpleExpiring("Copy URL") {
            CopyPasteManager.getInstance().setContents(StringSelection(PLUGIN_REPOSITORY_URL))
        }).notify(project)
    }

    private fun updater() = DesignerUpdater(
        latestReleaseUrl = URI(System.getProperty(DesignerUpdater.LATEST_RELEASE_URL_PROPERTY) ?: DesignerUpdater.DEFAULT_LATEST_RELEASE_URL),
        pluginVersion = ToolLocator.PLUGIN_VERSION,
        platform = designerPlatform(isWindows = SystemInfo.isWindows, isMac = SystemInfo.isMac),
        store = MauiDesignerSettings.downloadedDesigners(),
    )

    override fun dispose() {
        schedule?.cancel(false)
    }

    private class IndicatorProgress(private val indicator: ProgressIndicator) : UpdateProgress {
        override fun checkCanceled() = indicator.checkCanceled()

        override fun text(value: String) {
            indicator.text = value
        }

        override fun fraction(value: Double) {
            indicator.fraction = value
        }
    }

    companion object {
        private val LOG = Logger.getInstance(DesignerUpdateService::class.java)
        private const val GROUP = "MAUI Designer"
        private val CHECK_INTERVAL_MILLIS = TimeUnit.DAYS.toMillis(1)

        /** Rider's custom plugin repository for this plugin (docs/RELEASES.md). */
        const val PLUGIN_REPOSITORY_URL = "https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml"

        fun getInstance(): DesignerUpdateService = service()
    }
}

/** Starts the daily designer update check when the first project opens. */
class DesignerUpdateStartup : ProjectActivity {
    override suspend fun execute(project: Project) {
        DesignerUpdateService.getInstance().start()
    }
}
