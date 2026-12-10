// SPDX-License-Identifier: GPL-3.0-only
// Which of the designer's binding problems (designer.diagnostics) can be shown in the XAML
// editor: their ranges refer to the text the designer analysed, so only while the editor
// still has that text (docs/PROTOCOL.md section 8).
package dev.mauidesigner.rider.editor

import dev.mauidesigner.rider.protocol.BindingDiagnostic
import dev.mauidesigner.rider.session.DocumentSync

enum class ProblemSeverity {
    ERROR, WARNING, INFO;

    companion object {
        /** `error`, `warning` or `info`; anything else is shown as a warning. */
        fun of(severity: String): ProblemSeverity = when (severity.lowercase()) {
            "error" -> ERROR
            "info" -> INFO
            else -> WARNING
        }
    }
}

/** A problem to mark at `[start, end)` of the document. */
data class BindingProblem(val start: Int, val end: Int, val severity: ProblemSeverity, val message: String)

object BindingProblems {
    /**
     * The problems of [items] to mark in a document with [documentText]: none unless that text
     * is the XAML both sides agree on ([currentXaml]) and the one the problems were reported
     * for ([analyzedXaml]); line endings are compared normalized. Problems whose range is
     * empty or outside the text are dropped.
     */
    fun select(items: List<BindingDiagnostic>, analyzedXaml: String?, currentXaml: String?, documentText: CharSequence): List<BindingProblem> {
        if (items.isEmpty() || analyzedXaml == null || analyzedXaml != currentXaml) return emptyList()
        if (DocumentSync.normalize(documentText.toString()) != currentXaml) return emptyList()
        return items
            .filter { it.start >= 0 && it.start < it.end && it.end <= documentText.length }
            .map { BindingProblem(it.start, it.end, ProblemSeverity.of(it.severity), it.message) }
    }
}
