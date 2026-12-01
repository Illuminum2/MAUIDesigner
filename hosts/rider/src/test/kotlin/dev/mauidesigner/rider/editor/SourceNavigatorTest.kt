// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.editor

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class SourceNavigatorTest {
    @Test
    fun `start tag ends at the first closing bracket outside quotes`() {
        val text = """<Label Text="a > b" Style='{x}' />"""
        assertEquals(text.length, SourceNavigator.startTagEnd(text, 0, text.length))

        val container = "<Grid Padding=\"4\">\n  <Label />\n</Grid>"
        assertEquals("<Grid Padding=\"4\">".length, SourceNavigator.startTagEnd(container, 0, container.length))
    }
}
