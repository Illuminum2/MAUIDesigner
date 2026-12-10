// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import dev.mauidesigner.rider.protocol.DocumentApplied
import dev.mauidesigner.rider.protocol.DocumentLoad
import dev.mauidesigner.rider.protocol.HostFeatures
import dev.mauidesigner.rider.protocol.HostReady
import dev.mauidesigner.rider.protocol.Message
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.BeforeEach
import org.junit.jupiter.api.Test

class DocumentSyncTest {
    private val sent = mutableListOf<Message>()
    private val features = listOf(HostFeatures.REQUEST_BUILD, HostFeatures.REVEAL_SYMBOL, HostFeatures.DIAGNOSTICS)
    private val sync = DocumentSync("rider", features) { sent += it }
    private var documentText = "<A/>"
    private val writer: (String) -> Unit = { text ->
        documentText = text
        // The IDE fires the document listener synchronously inside the write.
        assertFalse(sync.onHostTextChanged(), "designer edits must not be echoed")
    }

    @BeforeEach
    fun connect() {
        sync.onDesignerReady(documentText, "/f.xaml")
        assertEquals(listOf(HostReady("rider", "/f.xaml", features), DocumentLoad("<A/>", "/f.xaml")), sent)
        sent.clear()
    }

    @Test
    fun `nothing is sent before the designer is ready`() {
        val fresh = DocumentSync("rider", features) { sent += it }
        fresh.openDocument("<B/>", "/f.xaml")
        assertTrue(sent.isEmpty())
        assertEquals("<B/>", fresh.currentXaml)
    }

    @Test
    fun `designer edit is applied once and acknowledged with its revision`() {
        val edit = sync.receiveDesignerChange("<B/>", 1)!!
        assertTrue(sync.applyDesignerEdit(edit, writer))
        assertEquals("<B/>", documentText)
        assertEquals("<B/>", sync.currentXaml)
        assertEquals(listOf(DocumentApplied(1)), sent)
    }

    @Test
    fun `a resent edit equal to the current xaml is only acknowledged`() {
        sync.applyDesignerEdit(sync.receiveDesignerChange("<B/>", 1)!!, writer)
        sent.clear()
        assertNull(sync.receiveDesignerChange("<B/>", 1))
        assertEquals(listOf(DocumentApplied(1)), sent)
    }

    @Test
    fun `document changed without xaml acknowledges and applies nothing`() {
        assertNull(sync.receiveDesignerChange(null, 5))
        assertEquals(listOf(DocumentApplied(5)), sent)
        assertNull(sync.receiveDesignerChange(null, null))
        assertEquals(1, sent.size)
    }

    @Test
    fun `line endings are normalized so CRLF xaml does not loop`() {
        sync.applyDesignerEdit(sync.receiveDesignerChange("<B>\r\n</B>", 2)!!, writer)
        assertEquals("<B>\n</B>", documentText)
        sent.clear()
        assertNull(sync.receiveDesignerChange("<B>\r\n</B>", 2))
        assertEquals(listOf(DocumentApplied(2)), sent)
    }

    @Test
    fun `designer edits are rejected while a host edit waits for its debounce`() {
        assertTrue(sync.onHostTextChanged())
        documentText = "<Typed/>"
        val edit = sync.receiveDesignerChange("<B/>", 3)!!
        assertFalse(sync.applyDesignerEdit(edit, writer))
        assertEquals("<Typed/>", documentText)
        assertTrue(sent.isEmpty(), "rejected edits are not acknowledged")

        sync.flushHostEdit(documentText)
        assertEquals(listOf(DocumentLoad("<Typed/>", "/f.xaml")), sent)
        assertFalse(sync.hostEditPending)
    }

    @Test
    fun `an edit received before the host text changed is stale`() {
        val edit = sync.receiveDesignerChange("<B/>", 3)!!
        sync.onHostTextChanged()
        sync.flushHostEdit("<C/>")
        assertFalse(sync.canApply(edit))
    }

    @Test
    fun `host edit equal to the current xaml is not sent`() {
        sync.onHostTextChanged()
        sync.flushHostEdit("<A/>")
        assertTrue(sent.isEmpty())
    }

    @Test
    fun `flush without a pending change does nothing`() {
        sync.flushHostEdit("<Other/>")
        assertTrue(sent.isEmpty())
    }

    @Test
    fun `host edits are not sent while disconnected but the reconnect handshake sends them`() {
        sync.onDisconnected()
        sync.onHostTextChanged()
        sync.flushHostEdit("<Offline/>")
        assertTrue(sent.isEmpty())
        sync.onDesignerReady("<Offline/>", "/f.xaml")
        assertEquals(listOf(HostReady("rider", "/f.xaml", features), DocumentLoad("<Offline/>", "/f.xaml")), sent)
    }

    @Test
    fun `closing rejects later edits and applies the final xaml`() {
        val queued = sync.receiveDesignerChange("<Queued/>", 4)!!
        val hadPending = sync.beginClose()
        assertFalse(hadPending)
        assertFalse(sync.applyDesignerEdit(queued, writer))
        assertFalse(sync.onHostTextChanged())

        assertTrue(sync.shouldApplyFinalXaml(hadPending, "<Final/>", documentText))
        sync.applyFinalXaml("<Final/>", writer)
        assertEquals("<Final/>", documentText)
    }

    @Test
    fun `final xaml is skipped when a host edit was pending, missing or unchanged`() {
        sync.onHostTextChanged()
        val hadPending = sync.beginClose()
        assertTrue(hadPending)
        assertFalse(sync.shouldApplyFinalXaml(hadPending, "<Final/>", "<A/>"))
        assertFalse(sync.shouldApplyFinalXaml(false, null, "<A/>"))
        assertFalse(sync.shouldApplyFinalXaml(false, "<A/>\r\n", "<A/>\n"))
    }
}
