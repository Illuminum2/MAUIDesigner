// SPDX-License-Identifier: GPL-3.0-only
// The Visual Studio host fills its toolbox tabs instead (DesignerPane.PopulateToolbox).
package dev.mauidesigner.rider.toolwindow

import com.intellij.icons.AllIcons
import com.intellij.openapi.ui.SimpleToolWindowPanel
import com.intellij.ui.ColoredTreeCellRenderer
import com.intellij.ui.DoubleClickListener
import com.intellij.ui.ScrollPaneFactory
import com.intellij.ui.SearchTextField
import com.intellij.ui.SimpleTextAttributes
import com.intellij.ui.treeStructure.Tree
import com.intellij.util.ui.tree.TreeUtil
import dev.mauidesigner.rider.editor.DesignerController
import dev.mauidesigner.rider.protocol.ToolboxCategories
import dev.mauidesigner.rider.protocol.ToolboxItem
import java.awt.BorderLayout
import java.awt.event.KeyAdapter
import java.awt.event.KeyEvent
import java.awt.event.MouseEvent
import javax.swing.JComponent
import javax.swing.JPanel
import javax.swing.JTree
import javax.swing.event.DocumentEvent
import javax.swing.tree.DefaultMutableTreeNode
import javax.swing.tree.DefaultTreeModel

class ToolboxPanel : DesignerStatePanel {
    private val root = DefaultMutableTreeNode()
    private val model = DefaultTreeModel(root)
    private val tree = Tree(model)
    private val search = SearchTextField(false)
    private var controller: DesignerController? = null
    private var items: List<ToolboxItem> = emptyList()

    override val component: JComponent

    init {
        tree.isRootVisible = false
        tree.showsRootHandles = true
        tree.emptyText.text = "Open a MAUI XAML file in the MAUI Designer tab"
        tree.cellRenderer = object : ColoredTreeCellRenderer() {
            override fun customizeCellRenderer(
                tree: JTree, value: Any?, selected: Boolean, expanded: Boolean, leaf: Boolean, row: Int, hasFocus: Boolean,
            ) {
                when (val data = (value as? DefaultMutableTreeNode)?.userObject) {
                    is String -> {
                        icon = AllIcons.Nodes.Folder
                        append(data, SimpleTextAttributes.REGULAR_BOLD_ATTRIBUTES)
                    }
                    is ToolboxItem -> {
                        icon = AllIcons.Nodes.Tag
                        append(data.displayName)
                        if (data.controlType != data.displayName) {
                            append("  " + data.controlType, SimpleTextAttributes.GRAYED_ATTRIBUTES)
                        }
                        toolTipText = "Double-click or press Enter to insert ${data.displayName}"
                    }
                }
            }
        }
        object : DoubleClickListener() {
            override fun onDoubleClick(event: MouseEvent): Boolean = insertSelected()
        }.installOn(tree)
        tree.addKeyListener(object : KeyAdapter() {
            override fun keyPressed(e: KeyEvent) {
                if (e.keyCode == KeyEvent.VK_ENTER && insertSelected()) e.consume()
            }
        })
        search.addDocumentListener(object : com.intellij.ui.DocumentAdapter() {
            override fun textChanged(e: DocumentEvent) = rebuild()
        })
        search.textEditor.addKeyListener(object : KeyAdapter() {
            override fun keyPressed(e: KeyEvent) {
                if (e.keyCode == KeyEvent.VK_ENTER) {
                    val first = TreeUtil.findNode(root) { (it.userObject as? ToolboxItem) != null }
                    if (first != null) {
                        TreeUtil.selectNode(tree, first)
                        insertSelected()
                    }
                } else if (e.keyCode == KeyEvent.VK_DOWN) {
                    tree.requestFocusInWindow()
                }
            }
        })

        val panel = SimpleToolWindowPanel(true, true)
        panel.toolbar = JPanel(BorderLayout()).apply { add(search, BorderLayout.CENTER) }
        panel.setContent(ScrollPaneFactory.createScrollPane(tree))
        component = panel
    }

    override fun refresh(controller: DesignerController?) {
        val newItems = controller?.toolbox.orEmpty()
        if (controller === this.controller && newItems == items) return
        this.controller = controller
        items = newItems
        rebuild()
    }

    private fun rebuild() {
        val filter = search.text.trim()
        root.removeAllChildren()
        items.filter {
            filter.isEmpty() || it.displayName.contains(filter, ignoreCase = true) || it.controlType.contains(filter, ignoreCase = true)
        }
            .groupBy { ToolboxCategories.normalize(it.category) }
            .entries
            .sortedWith(compareBy({ ToolboxCategories.order(it.key) }, { it.key }))
            .forEach { (category, members) ->
                val categoryNode = DefaultMutableTreeNode(category)
                members.sortedBy { it.displayName }.forEach { categoryNode.add(DefaultMutableTreeNode(it, false)) }
                root.add(categoryNode)
            }
        model.reload()
        TreeUtil.expandAll(tree)
    }

    private fun insertSelected(): Boolean {
        val item = (tree.lastSelectedPathComponent as? DefaultMutableTreeNode)?.userObject as? ToolboxItem ?: return false
        controller?.session?.insertControl(item.controlType) ?: return false
        return true
    }
}
