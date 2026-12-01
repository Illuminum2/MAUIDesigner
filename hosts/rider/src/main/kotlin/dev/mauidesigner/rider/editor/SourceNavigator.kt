// SPDX-License-Identifier: GPL-3.0-only
// Links the designer's selection and the XAML editor's caret (docs/PROTOCOL.md section 6).
package dev.mauidesigner.rider.editor

import com.intellij.openapi.Disposable
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.Editor
import com.intellij.openapi.editor.EditorFactory
import com.intellij.openapi.editor.ScrollType
import com.intellij.openapi.editor.colors.EditorColors
import com.intellij.openapi.editor.event.CaretEvent
import com.intellij.openapi.editor.event.CaretListener
import com.intellij.openapi.editor.markup.HighlighterLayer
import com.intellij.openapi.editor.markup.HighlighterTargetArea
import com.intellij.openapi.editor.markup.RangeHighlighter
import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.fileEditor.TextEditor
import com.intellij.openapi.fileEditor.ex.FileEditorProviderManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VirtualFile
import dev.mauidesigner.rider.settings.MauiDesignerSettings

class SourceNavigator(
    private val project: Project,
    private val file: VirtualFile,
    private val document: Document,
) {
    private var ownCaretMoves = 0
    private val highlighters = ArrayList<RangeHighlighter>()
    private var highlighted: IntRange? = null

    /** Runs [action] without reporting the caret moves it causes (applying designer edits, revealing). */
    fun <T> withoutCaretEvents(action: () -> T): T {
        ownCaretMoves++
        try {
            return action()
        } finally {
            ownCaretMoves--
        }
    }

    /** Calls [onUserCaretMove] with the caret offset whenever the user moves the caret in this file. */
    fun listenToCaret(parent: Disposable, onUserCaretMove: (Int) -> Unit) {
        EditorFactory.getInstance().eventMulticaster.addCaretListener(object : CaretListener {
            override fun caretPositionChanged(event: CaretEvent) {
                val editor = event.editor
                if (editor.document != document || editor.project != project) return
                val offset = editor.caretModel.offset
                if (highlighted?.contains(offset) == false) clearHighlight()
                if (ownCaretMoves > 0 || !MauiDesignerSettings.getInstance().state.selectElementAtCaret) return
                onUserCaretMove(offset)
            }
        }, parent)
    }

    /**
     * Shows the element at `[start, end)`: the caret goes to its start tag (unless it is
     * already inside the element), which is scrolled into view and highlighted.
     * [showTextEditor] switches this file from the designer tab to the XAML editor first.
     */
    fun reveal(start: Int, end: Int, showTextEditor: Boolean) {
        if (!MauiDesignerSettings.getInstance().state.revealSelectionInXaml) return
        val text = document.immutableCharSequence
        if (start < 0 || end > text.length || start >= end || text[start] != '<') return

        val manager = FileEditorManager.getInstance(project)
        if (showTextEditor && manager.getSelectedEditor(file) is MauiDesignerFileEditor) {
            FileEditorProviderManager.getInstance().getProviderList(project, file)
                .firstOrNull { it.editorTypeId != MauiDesignerEditorProvider.EDITOR_TYPE_ID }
                ?.let { manager.setSelectedEditor(file, it.editorTypeId) }
        }
        val editors = manager.getAllEditors(file).filterIsInstance<TextEditor>().map { it.editor }
        if (editors.isEmpty()) return

        clearHighlight()
        val startTag = start until startTagEnd(text, start, end)
        withoutCaretEvents {
            editors.forEach { editor -> show(editor, start, end, startTag) }
        }
        highlighted = start until end
    }

    fun clearHighlight() {
        highlighters.forEach { if (it.isValid) it.dispose() }
        highlighters.clear()
        highlighted = null
    }

    private fun show(editor: Editor, start: Int, end: Int, startTag: IntRange) {
        val caret = editor.caretModel
        if (caret.offset !in start until end) caret.moveToOffset(start)
        editor.scrollingModel.scrollToCaret(ScrollType.MAKE_VISIBLE)
        highlighters += editor.markupModel.addRangeHighlighter(
            EditorColors.SEARCH_RESULT_ATTRIBUTES,
            startTag.first,
            startTag.last + 1,
            HighlighterLayer.SELECTION - 1,
            HighlighterTargetArea.EXACT_RANGE,
        )
    }

    companion object {
        /** The end of the start tag that begins at [start]: the `>` outside attribute quotes, inclusive. */
        fun startTagEnd(text: CharSequence, start: Int, end: Int): Int {
            var quote: Char? = null
            for (i in start + 1 until end) {
                val c = text[i]
                when {
                    quote != null -> if (c == quote) quote = null
                    c == '"' || c == '\'' -> quote = c
                    c == '>' -> return i + 1
                }
            }
            return end
        }
    }
}
