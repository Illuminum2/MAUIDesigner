// SPDX-License-Identifier: GPL-3.0-only
// A grouped table; the Visual Studio host shows the same data in its property grid
// (DesignerSelectionProxy.cs).
package dev.mauidesigner.rider.toolwindow

import com.intellij.openapi.ui.ComboBox
import com.intellij.openapi.ui.SimpleToolWindowPanel
import com.intellij.ui.ColoredTableCellRenderer
import com.intellij.ui.ScrollPaneFactory
import com.intellij.ui.SimpleTextAttributes
import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBTextField
import com.intellij.ui.table.JBTable
import com.intellij.util.ui.JBUI
import com.intellij.util.ui.UIUtil
import dev.mauidesigner.rider.editor.DesignerController
import dev.mauidesigner.rider.protocol.PropertySnapshot
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import javax.swing.DefaultCellEditor
import javax.swing.DefaultComboBoxModel
import javax.swing.JComponent
import javax.swing.JTable
import javax.swing.ListSelectionModel
import javax.swing.table.AbstractTableModel
import javax.swing.table.TableCellEditor

/** Rows of the properties table: a category header or a property. */
sealed interface PropertyRow {
    data class Category(val name: String) : PropertyRow
    data class Property(val property: PropertySnapshot) : PropertyRow
}

object PropertyRows {
    /** Groups by category in the designer's order of first appearance. */
    fun build(selection: SelectionSnapshot?): List<PropertyRow> {
        if (selection == null || selection.selectionCount == 0) return emptyList()
        return selection.properties
            .groupBy { it.category.ifBlank { "Misc" } }
            .flatMap { (category, properties) ->
                listOf<PropertyRow>(PropertyRow.Category(category)) + properties.map { PropertyRow.Property(it) }
            }
    }

    /** Choices for the combo editor, or null for a text field. */
    fun choices(property: PropertySnapshot): List<String>? = when {
        !property.enumValues.isNullOrEmpty() -> property.enumValues
        property.valueType == "System.Boolean" -> listOf("True", "False")
        else -> null
    }
}

class PropertiesPanel : DesignerStatePanel {
    private val header = JBLabel().apply { border = JBUI.Borders.empty(4, 8) }
    private val tableModel = Model()
    private val table = object : JBTable(tableModel) {
        override fun getCellEditor(row: Int, column: Int): TableCellEditor {
            val property = (tableModel.rows.getOrNull(row) as? PropertyRow.Property)?.property
            val choices = property?.let(PropertyRows::choices)
            if (choices != null) {
                val combo = ComboBox(DefaultComboBoxModel(choices.toTypedArray()))
                combo.selectedItem = property.value
                return DefaultCellEditor(combo).apply { clickCountToStart = 1 }
            }
            return DefaultCellEditor(JBTextField()).apply { clickCountToStart = 1 }
        }
    }
    private var controller: DesignerController? = null
    private var selection: SelectionSnapshot? = null

    override val component: JComponent

    init {
        table.setShowGrid(false)
        table.tableHeader.reorderingAllowed = false
        table.selectionModel.selectionMode = ListSelectionModel.SINGLE_SELECTION
        table.putClientProperty("terminateEditOnFocusLost", true)
        table.setDefaultRenderer(Any::class.java, object : ColoredTableCellRenderer() {
            override fun customizeCellRenderer(
                table: JTable, value: Any?, selected: Boolean, hasFocus: Boolean, row: Int, column: Int,
            ) {
                when (val r = tableModel.rows.getOrNull(row)) {
                    is PropertyRow.Category -> {
                        if (column == 0) append(r.name, SimpleTextAttributes.REGULAR_BOLD_ATTRIBUTES)
                        if (!selected) background = UIUtil.getPanelBackground()
                    }
                    is PropertyRow.Property -> {
                        val text = (if (column == 0) r.property.name else r.property.value).orEmpty()
                        append(text, if (r.property.isReadOnly) SimpleTextAttributes.GRAYED_ATTRIBUTES else SimpleTextAttributes.REGULAR_ATTRIBUTES)
                        toolTipText = "${r.property.name}: ${r.property.valueType}" + if (r.property.isReadOnly) " (read-only)" else ""
                    }
                    null -> Unit
                }
            }
        })
        val panel = SimpleToolWindowPanel(true, true)
        panel.toolbar = header
        panel.setContent(ScrollPaneFactory.createScrollPane(table))
        component = panel
        updateHeader()
    }

    override fun refresh(controller: DesignerController?) {
        val newSelection = controller?.selection
        table.emptyText.text = emptyStateText(controller, "Select an element in the designer")
        if (controller === this.controller && newSelection == selection) return
        this.controller = controller
        selection = newSelection
        if (table.isEditing) table.cellEditor?.cancelCellEditing()
        tableModel.rows = PropertyRows.build(newSelection)
        tableModel.fireTableDataChanged()
        updateHeader()
    }

    private fun updateHeader() {
        val current = selection
        val controller = controller
        header.text = when {
            // The table's empty text says why there is nothing.
            controller == null || !controller.isRunning -> ""
            current == null || current.selectionCount == 0 -> "No selection"
            current.selectionCount > 1 -> "${current.selectionCount} elements selected"
            else -> current.displayName
        }
        header.isVisible = header.text.isNotEmpty()
    }

    private inner class Model : AbstractTableModel() {
        var rows: List<PropertyRow> = emptyList()

        override fun getRowCount() = rows.size

        override fun getColumnCount() = 2

        override fun getColumnName(column: Int) = if (column == 0) "Property" else "Value"

        override fun getValueAt(row: Int, column: Int): Any? = when (val r = rows[row]) {
            is PropertyRow.Category -> if (column == 0) r.name else ""
            is PropertyRow.Property -> if (column == 0) r.property.name else r.property.value
        }

        override fun isCellEditable(row: Int, column: Int): Boolean {
            val property = (rows.getOrNull(row) as? PropertyRow.Property)?.property ?: return false
            return column == 1 && !property.isReadOnly && selection?.elementId != null
        }

        override fun setValueAt(value: Any?, row: Int, column: Int) {
            val r = rows.getOrNull(row) as? PropertyRow.Property ?: return
            val elementId = selection?.elementId ?: return
            val text = (value as? String)?.takeIf { it.isNotEmpty() }
            if (text == r.property.value) return
            rows = rows.toMutableList().also { it[row] = PropertyRow.Property(r.property.copy(value = text)) }
            fireTableRowsUpdated(row, row)
            controller?.session?.setProperty(elementId, r.property.name, text)
        }
    }
}
