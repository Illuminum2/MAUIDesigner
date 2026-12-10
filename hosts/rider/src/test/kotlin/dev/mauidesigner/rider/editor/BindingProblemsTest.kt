// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.editor

import dev.mauidesigner.rider.protocol.BindingDiagnostic
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class BindingProblemsTest {
    private val xaml = "<ContentPage x:DataType=\"vm:MainViewModel\">\n  <Label Text=\"{Binding Nmae}\" />\n</ContentPage>"
    private val unknown = BindingDiagnostic("UnknownMember", "error", "Text: 'Nmae' is not a public property of MainViewModel.", 58, 73)
    private val missing = BindingDiagnostic("MissingDataType", "info", "No x:DataType.", 0, 44)
    private val mismatch = BindingDiagnostic("TypeMismatch", "Warning", "Text expects a string.", 49, 76)

    @Test
    fun `problems of the agreed text are shown with their severity`() {
        assertEquals(
            listOf(
                BindingProblem(58, 73, ProblemSeverity.ERROR, unknown.message),
                BindingProblem(0, 44, ProblemSeverity.INFO, missing.message),
                BindingProblem(49, 76, ProblemSeverity.WARNING, mismatch.message),
            ),
            BindingProblems.select(listOf(unknown, missing, mismatch), xaml, xaml, xaml),
        )
        assertEquals(ProblemSeverity.WARNING, ProblemSeverity.of("hint"))
    }

    @Test
    fun `line endings do not matter`() {
        assertEquals(1, BindingProblems.select(listOf(unknown), xaml, xaml, xaml.replace("\n", "\r\n")).size)
    }

    @Test
    fun `problems are dropped once the text changed`() {
        val typed = xaml.replace("Nmae", "Name")
        // The user typed: the editor differs from the text both sides agree on.
        assertEquals(emptyList<BindingProblem>(), BindingProblems.select(listOf(unknown), xaml, xaml, typed))
        // The edit went to the designer, which has not analysed it yet.
        assertEquals(emptyList<BindingProblem>(), BindingProblems.select(listOf(unknown), xaml, typed, typed))
        assertEquals(emptyList<BindingProblem>(), BindingProblems.select(listOf(unknown), null, xaml, xaml))
    }

    @Test
    fun `empty and out of range problems are dropped`() {
        val outside = unknown.copy(start = 80, end = xaml.length + 1)
        val negative = unknown.copy(start = -1, end = 4)
        val empty = unknown.copy(start = 10, end = 10)
        val atEnd = unknown.copy(start = xaml.length - 1, end = xaml.length)
        assertEquals(
            listOf(BindingProblem(xaml.length - 1, xaml.length, ProblemSeverity.ERROR, unknown.message)),
            BindingProblems.select(listOf(outside, negative, empty, atEnd), xaml, xaml, xaml),
        )
    }
}
