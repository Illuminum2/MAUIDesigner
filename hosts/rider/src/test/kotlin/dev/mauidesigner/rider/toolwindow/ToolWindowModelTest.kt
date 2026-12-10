// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.toolwindow

import dev.mauidesigner.rider.protocol.HierarchyItem
import dev.mauidesigner.rider.protocol.PropertySnapshot
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class ToolWindowModelTest {
    private fun item(id: String, parent: String?, depth: Int) =
        HierarchyItem(id, parent, id, depth, 0, false, false, false, false)

    @Test
    fun `hierarchy tree is rebuilt from the flat depth-ordered list`() {
        val roots = HierarchyTree.build(listOf(
            item("page", null, 0), item("grid", "page", 1), item("a", "grid", 2), item("b", "grid", 2),
            item("label", "page", 1), item("orphan", null, 2),
        ))
        assertEquals(listOf("page"), roots.map { it.item.elementId })
        val page = roots.single()
        assertEquals(listOf("grid", "label"), page.children.map { it.item.elementId })
        assertEquals(listOf("a", "b"), page.children[0].children.map { it.item.elementId })
        assertEquals(listOf("orphan"), page.children[1].children.map { it.item.elementId }, "no parent id: depth decides")
    }

    @Test
    fun `properties are grouped by category in designer order`() {
        fun p(name: String, category: String, type: String = "System.String", enums: List<String>? = null) =
            PropertySnapshot(name, null, type, category, false, enums)
        val selection = SelectionSnapshot(1, "e", "Button",
            listOf(p("Text", "Common"), p("Margin", "Layout"), p("IsVisible", "Common", "System.Boolean")),
            true, true, true, true, true, true, true)
        val rows = PropertyRows.build(selection)
        assertEquals(listOf("Common", "Text", "IsVisible", "Layout", "Margin"), rows.map {
            when (it) { is PropertyRow.Category -> it.name; is PropertyRow.Property -> it.property.name }
        })
        assertEquals(listOf("True", "False"), PropertyRows.choices(p("IsVisible", "", "System.Boolean")))
        assertEquals(listOf("Start", "End"), PropertyRows.choices(p("H", "", enums = listOf("Start", "End"))))
        assertNull(PropertyRows.choices(p("Text", "")))
        assertEquals(emptyList<PropertyRow>(), PropertyRows.build(selection.copy(selectionCount = 0)))
    }

    @Test
    fun `unset properties show their default and only set ones can be reset`() {
        val unset = PropertySnapshot("IsVisible", null, "System.Boolean", isSet = false, defaultValue = "True")
        val set = PropertySnapshot("IsVisible", "False", "System.Boolean", isSet = true, defaultValue = "True")
        assertEquals("True", unset.displayValue)
        assertEquals("False", set.displayValue)
        assertFalse(PropertyRows.canReset(unset))
        assertTrue(PropertyRows.canReset(set))
        assertFalse(PropertyRows.canReset(set.copy(isReadOnly = true)))
    }

    @Test
    fun `without isSet a property with a value counts as set`() {
        val legacyGridRow = PropertySnapshot("Grid.Row", "0", "System.Int32")
        assertTrue(legacyGridRow.isSetOrLegacy)
        assertEquals("0", legacyGridRow.displayValue)
        assertFalse(PropertySnapshot("Text", null).isSetOrLegacy)
    }
}
