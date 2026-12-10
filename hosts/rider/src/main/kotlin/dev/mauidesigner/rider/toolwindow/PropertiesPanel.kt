// SPDX-License-Identifier: GPL-3.0-only
// A grouped table; the Visual Studio host shows the same data in its property grid
// (DesignerSelectionProxy.cs).
package dev.mauidesigner.rider.toolwindow

import com.intellij.openapi.actionSystem.ActionManager
import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.DefaultActionGroup
import com.intellij.openapi.project.DumbAwareAction
import com.intellij.openapi.ui.ComboBox
import com.intellij.openapi.ui.SimpleToolWindowPanel
import com.intellij.ui.ColoredTableCellRenderer
import com.intellij.ui.PopupHandler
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
import java.awt.Component
import java.awt.Point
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

    /** Whether "Reset to Default" applies: the XAML sets the property. */
    fun canReset(property: PropertySnapshot): Boolean = property.isSetOrLegacy && !property.isReadOnly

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
                combo.selectedItem = property.displayValue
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
                        // Set properties have a bold name; unset ones show their default, greyed.
                        val property = r.property
                        val attributes = when {
                            column == 0 && property.isSetOrLegacy -> SimpleTextAttributes.REGULAR_BOLD_ATTRIBUTES
                            property.isReadOnly || (column == 1 && !property.isSetOrLegacy) -> SimpleTextAttributes.GRAYED_ATTRIBUTES
                            else -> SimpleTextAttributes.REGULAR_ATTRIBUTES
                        }
                        append((if (column == 0) property.name else property.displayValue).orEmpty(), attributes)
                        toolTipText = "${property.name}: ${property.valueType}" + when {
                            property.isReadOnly -> " (read-only)"
                            !property.isSetOrLegacy -> " (default)"
                            else -> ""
                        }
                    }
                    null -> Unit
                }
            }
        })
        installContextMenu()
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

    /** Right-click selects the row under the mouse and offers "Reset to Default". */
    private fun installContextMenu() {
        val group = DefaultActionGroup(ResetAction())
        table.addMouseListener(object : PopupHandler() {
            override fun invokePopup(comp: Component, x: Int, y: Int) {
                val row = table.rowAtPoint(Point(x, y)).takeIf { it >= 0 } ?: return
                table.setRowSelectionInterval(row, row)
                val menu = ActionManager.getInstance().createActionPopupMenu(CONTEXT_MENU_PLACE, group)
                menu.setTargetComponent(table)
                menu.component.show(comp, x, y)
            }
        })
    }

    private fun selectedProperty(): PropertySnapshot? =
        (tableModel.rows.getOrNull(table.selectedRow) as? PropertyRow.Property)?.property

    /** Removes the attribute: setProperty without a value. */
    private inner class ResetAction : DumbAwareAction("Reset to Default", "Remove the attribute from the XAML", null) {
        override fun getActionUpdateThread() = ActionUpdateThread.EDT

        override fun update(e: AnActionEvent) {
            e.presentation.isEnabled = controller?.isRunning == true && selection?.elementId != null &&
                selectedProperty()?.let(PropertyRows::canReset) == true
        }

        override fun actionPerformed(e: AnActionEvent) {
            val elementId = selection?.elementId ?: return
            val property = selectedProperty() ?: return
            if (table.isEditing) table.cellEditor?.cancelCellEditing()
            controller?.session?.setProperty(elementId, property.name, null)
        }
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
            is PropertyRow.Property -> if (column == 0) r.property.name else r.property.displayValue
        }

        override fun isCellEditable(row: Int, column: Int): Boolean {
            val property = (rows.getOrNull(row) as? PropertyRow.Property)?.property ?: return false
            return column == 1 && !property.isReadOnly && selection?.elementId != null
        }

        override fun setValueAt(value: Any?, row: Int, column: Int) {
            val r = rows.getOrNull(row) as? PropertyRow.Property ?: return
            val elementId = selection?.elementId ?: return
            val text = (value as? String)?.takeIf { it.isNotEmpty() }
            // Leaving the shown value (an unset property's default included) unchanged writes nothing;
            // clearing a set value removes the attribute.
            if (text == r.property.displayValue) return
            val edited = r.property.copy(value = text, isSet = text != null)
            rows = rows.toMutableList().also { it[row] = PropertyRow.Property(edited) }
            fireTableRowsUpdated(row, row)
            controller?.session?.setProperty(elementId, r.property.name, text)
        }
    }

    private companion object {
        const val CONTEXT_MENU_PLACE = "MauiDesignerPropertiesPopup"
    }
}
