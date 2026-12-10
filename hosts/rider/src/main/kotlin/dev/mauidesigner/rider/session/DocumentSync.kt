// SPDX-License-Identifier: GPL-3.0-only
// The document-sync rules of MauiDesigner.Host DesignerSession.cs and the Visual Studio
// host's DesignerPane.cs.
package dev.mauidesigner.rider.session

import dev.mauidesigner.rider.protocol.DocumentApplied
import dev.mauidesigner.rider.protocol.DocumentLoad
import dev.mauidesigner.rider.protocol.HostReady
import dev.mauidesigner.rider.protocol.Message

/** A designer edit captured on receipt, applied later if nothing newer happened meanwhile. */
data class PendingDesignerEdit(
    val xaml: String,
    val revision: Long?,
    val hostXamlAtReceipt: String?,
    val generation: Int,
)

/**
 * Host-side document state for one designer session. Not thread-safe: the IDE confines
 * it to the EDT. All XAML is compared with normalized line endings, because IntelliJ
 * documents always use `\n`.
 *
 * - Designer edits (`document.changed`) are applied unless a host edit is still waiting
 *   for its debounce, the session is closing, or the host text changed since receipt.
 *   An edit equal to the current XAML is only acknowledged.
 * - Host edits are debounced and sent as `document.load`; changes caused by applying a
 *   designer edit are not echoed back, and neither is text equal to the current XAML.
 */
class DocumentSync(
    private val hostKind: String,
    /** Sent in every `host.ready`: the optional designer requests the host handles. */
    private val features: List<String>,
    private val post: (Message) -> Unit,
) {
    var fileName: String? = null
        private set

    /** The XAML both sides agree on: last sent to, or accepted from, the designer. */
    var currentXaml: String? = null
        private set

    var designerReady: Boolean = false
        private set

    var hostEditPending: Boolean = false
        private set

    var isClosing: Boolean = false
        private set

    var applyingDesignerEdit: Boolean = false
        private set

    var generation: Int = 0
        private set

    /** `DesignerSession.OpenDocument`: remember the text and send it once the designer is ready. */
    fun openDocument(xaml: String, fileName: String?) {
        this.fileName = fileName
        currentXaml = normalize(xaml)
        if (designerReady) post(DocumentLoad(currentXaml!!, fileName))
    }

    /** Handshake (also on every reconnect): `host.ready`, then the current text. */
    fun onDesignerReady(currentText: String, fileName: String?) {
        designerReady = true
        post(HostReady(hostKind, fileName, features))
        openDocument(currentText, fileName)
    }

    fun onDisconnected() {
        designerReady = false
    }

    /**
     * `document.changed` arrived. Returns the edit to apply, or null when it only needed
     * an acknowledgement (same text as the host already has) or carried no XAML.
     */
    fun receiveDesignerChange(xaml: String?, revision: Long?): PendingDesignerEdit? {
        val normalized = xaml?.let(::normalize)
        if (normalized == null || normalized == currentXaml) {
            revision?.let { post(DocumentApplied(it)) }
            return null
        }
        return PendingDesignerEdit(normalized, revision, currentXaml, generation)
    }

    /** `DesignerSession.ShouldAcceptDesignerEdit` + `CanAcceptDesignerEdit`. */
    fun canApply(edit: PendingDesignerEdit): Boolean =
        !isClosing &&
            !hostEditPending &&
            edit.generation == generation &&
            (edit.hostXamlAtReceipt == null || edit.hostXamlAtReceipt == currentXaml)

    /**
     * Writes [edit] through [writeDocument] (one undoable command in the IDE) and
     * acknowledges it. Document events raised while writing are not echoed.
     */
    fun applyDesignerEdit(edit: PendingDesignerEdit, writeDocument: (String) -> Unit): Boolean {
        if (!canApply(edit)) return false
        writeSuppressingEcho(edit.xaml, writeDocument)
        currentXaml = edit.xaml
        edit.revision?.let { post(DocumentApplied(it)) }
        return true
    }

    /** The IDE document changed. Returns true when the caller should (re)start the debounce. */
    fun onHostTextChanged(): Boolean {
        if (applyingDesignerEdit || isClosing) return false
        hostEditPending = true
        return true
    }

    /** The debounce elapsed: send the text unless the designer already has it. */
    fun flushHostEdit(currentText: String) {
        if (!hostEditPending || isClosing) return
        hostEditPending = false
        if (normalize(currentText) == currentXaml) return
        openDocument(currentText, fileName)
    }

    /**
     * Starts closing: designer edits are rejected from now on. Returns whether a host
     * edit was still waiting for its debounce, which makes the designer's final XAML stale.
     */
    fun beginClose(): Boolean {
        val hadPendingHostEdit = hostEditPending
        hostEditPending = false
        isClosing = true
        generation++
        return hadPendingHostEdit
    }

    /** `DesignerSession.ShouldApplyFinalXaml`, plus: skip when the text is already the same. */
    fun shouldApplyFinalXaml(hadPendingHostEdit: Boolean, finalXaml: String?, currentText: String): Boolean =
        !hadPendingHostEdit && finalXaml != null && normalize(finalXaml) != normalize(currentText)

    fun applyFinalXaml(finalXaml: String, writeDocument: (String) -> Unit) {
        val normalized = normalize(finalXaml)
        writeSuppressingEcho(normalized, writeDocument)
        currentXaml = normalized
    }

    private fun writeSuppressingEcho(xaml: String, writeDocument: (String) -> Unit) {
        applyingDesignerEdit = true
        try {
            writeDocument(xaml)
        } finally {
            applyingDesignerEdit = false
        }
    }

    companion object {
        fun normalize(text: String): String =
            if (text.indexOf('\r') < 0) text else text.replace("\r\n", "\n").replace('\r', '\n')
    }
}
