// SPDX-License-Identifier: GPL-3.0-only
// Marks the designer's binding problems in every editor of the XAML document: underlined like
// Rider's own problems, with error-stripe marks and a gutter icon whose tooltip is the message.
package dev.mauidesigner.rider.editor

import com.intellij.icons.AllIcons
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.colors.CodeInsightColors
import com.intellij.openapi.editor.impl.DocumentMarkupModel
import com.intellij.openapi.editor.markup.GutterIconRenderer
import com.intellij.openapi.editor.markup.HighlighterLayer
import com.intellij.openapi.editor.markup.HighlighterTargetArea
import com.intellij.openapi.editor.markup.RangeHighlighter
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.text.StringUtil
import javax.swing.Icon

/** Call on the EDT. */
class BindingProblemHighlighter(private val project: Project, private val document: Document) {
    private val highlighters = ArrayList<RangeHighlighter>()

    val isShowing: Boolean get() = highlighters.isNotEmpty()

    /** Replaces the marks with [problems]. */
    fun show(problems: List<BindingProblem>) {
        clear()
        if (problems.isEmpty()) return
        val markup = DocumentMarkupModel.forDocument(document, project, true)
        problems.forEach { problem ->
            val attributes = when (problem.severity) {
                ProblemSeverity.ERROR -> CodeInsightColors.ERRORS_ATTRIBUTES
                ProblemSeverity.WARNING -> CodeInsightColors.WARNINGS_ATTRIBUTES
                ProblemSeverity.INFO -> CodeInsightColors.WEAK_WARNING_ATTRIBUTES
            }
            highlighters += markup.addRangeHighlighter(
                attributes, problem.start, problem.end, HighlighterLayer.ERROR, HighlighterTargetArea.EXACT_RANGE,
            ).apply {
                errorStripeTooltip = tooltip(problem)
                gutterIconRenderer = ProblemIcon(problem)
            }
        }
    }

    fun clear() {
        highlighters.forEach { if (it.isValid) it.dispose() }
        highlighters.clear()
    }

    private class ProblemIcon(private val problem: BindingProblem) : GutterIconRenderer() {
        override fun getIcon(): Icon = when (problem.severity) {
            ProblemSeverity.ERROR -> AllIcons.General.Error
            ProblemSeverity.WARNING -> AllIcons.General.Warning
            ProblemSeverity.INFO -> AllIcons.General.Information
        }

        override fun getTooltipText(): String = tooltip(problem)

        override fun equals(other: Any?): Boolean = other is ProblemIcon && other.problem == problem

        override fun hashCode(): Int = problem.hashCode()
    }

    private companion object {
        // Tooltips are HTML; messages name generic types such as List<string>.
        fun tooltip(problem: BindingProblem) = "MAUI Designer: " + StringUtil.escapeXmlEntities(problem.message)
    }
}
