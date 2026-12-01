// SPDX-License-Identifier: GPL-3.0-only
// Counterpart of hosts/visualstudio/Hierarchy/DesignerHierarchyToolWindow.cs.
package dev.mauidesigner.rider.toolwindow

import com.intellij.icons.AllIcons
import com.intellij.openapi.actionSystem.ActionGroup
import com.intellij.openapi.actionSystem.ActionManager
import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnAction
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.DefaultActionGroup
import com.intellij.openapi.actionSystem.Separator
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.DumbAwareAction
import com.intellij.openapi.ui.SimpleToolWindowPanel
import com.intellij.ui.ColoredTreeCellRenderer
import com.intellij.ui.PopupHandler
import com.intellij.ui.ScrollPaneFactory
import com.intellij.ui.SimpleTextAttributes
import com.intellij.ui.treeStructure.Tree
import com.intellij.util.ui.tree.TreeUtil
import dev.mauidesigner.rider.editor.DesignerController
import dev.mauidesigner.rider.protocol.Commands
import dev.mauidesigner.rider.protocol.HierarchyItem
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import java.awt.Component
import java.awt.datatransfer.DataFlavor
import java.awt.datatransfer.StringSelection
import java.awt.datatransfer.Transferable
import java.awt.event.KeyAdapter
import java.awt.event.KeyEvent
import javax.swing.DropMode
import javax.swing.Icon
import javax.swing.JComponent
import javax.swing.JTree
import javax.swing.TransferHandler
import javax.swing.tree.DefaultMutableTreeNode
import javax.swing.tree.DefaultTreeModel
import javax.swing.tree.TreePath

class HierarchyPanel : DesignerStatePanel {
    private val root = DefaultMutableTreeNode()
    private val model = DefaultTreeModel(root)
    private val tree = Tree(model)
    private var controller: DesignerController? = null
    private var items: List<HierarchyItem> = emptyList()
    private var updating = false

    override val component: JComponent

    init {
        tree.isRootVisible = false
        tree.showsRootHandles = true
        tree.emptyText.text = "No designer is active"
        tree.cellRenderer = object : ColoredTreeCellRenderer() {
            override fun customizeCellRenderer(
                tree: JTree, value: Any?, selected: Boolean, expanded: Boolean, leaf: Boolean, row: Int, hasFocus: Boolean,
            ) {
                val item = (value as? DefaultMutableTreeNode)?.userObject as? HierarchyItem ?: return
                icon = AllIcons.Nodes.Tag
                append(item.displayName, if (item.isSelected) SimpleTextAttributes.REGULAR_BOLD_ATTRIBUTES else SimpleTextAttributes.REGULAR_ATTRIBUTES)
                toolTipText = "${item.displayName} (${item.childCount} children)"
            }
        }
        tree.addTreeSelectionListener {
            if (!updating) selectedItem()?.let { controller?.session?.selectElement(it.elementId) }
        }
        tree.addKeyListener(object : KeyAdapter() {
            override fun keyPressed(e: KeyEvent) {
                if ((e.keyCode == KeyEvent.VK_DELETE || e.keyCode == KeyEvent.VK_BACK_SPACE) && selectedItem()?.canDelete == true) {
                    controller?.postCommand(Commands.DELETE)
                    e.consume()
                }
            }
        })
        installDragToReparent()

        val moveUp = ItemAction("Move Up", "Move the selected element up", AllIcons.Actions.MoveUp, Commands.MOVE_UP) { it.canMoveUp }
        val moveDown = ItemAction("Move Down", "Move the selected element down", AllIcons.Actions.MoveDown, Commands.MOVE_DOWN) { it.canMoveDown }
        val delete = ItemAction("Delete", "Delete the selected element", AllIcons.General.Delete, Commands.DELETE) { it.canDelete }
        val actions = DefaultActionGroup(moveUp, moveDown, delete)
        installContextMenu(DefaultActionGroup(
            moveUp, moveDown, delete, Separator.getInstance(),
            WrapInGroup(),
            SelectionAction("Unwrap", Commands.UNWRAP) { it.canUnwrap },
            DefaultActionGroup("Grid", true).apply {
                add(SelectionAction("Insert Row Above", Commands.INSERT_ROW_ABOVE) { it.canEditGridRows })
                add(SelectionAction("Insert Row Below", Commands.INSERT_ROW_BELOW) { it.canEditGridRows })
                add(SelectionAction("Insert Column Before", Commands.INSERT_COLUMN_BEFORE) { it.canEditGridColumns })
                add(SelectionAction("Insert Column After", Commands.INSERT_COLUMN_AFTER) { it.canEditGridColumns })
                addSeparator()
                add(SelectionAction("Delete Row", Commands.DELETE_ROW) { it.canDeleteGridRow })
                add(SelectionAction("Delete Column", Commands.DELETE_COLUMN) { it.canDeleteGridColumn })
            },
        ))
        val toolbar = ActionManager.getInstance().createActionToolbar("MauiDesignerHierarchy", actions, true)
        val panel = SimpleToolWindowPanel(true, true)
        toolbar.targetComponent = panel
        panel.toolbar = toolbar.component
        panel.setContent(ScrollPaneFactory.createScrollPane(tree))
        component = panel
    }

    override fun refresh(controller: DesignerController?) {
        val newItems = controller?.hierarchy.orEmpty()
        if (controller === this.controller && newItems == items) return
        this.controller = controller
        items = newItems
        updating = true
        try {
            root.removeAllChildren()
            HierarchyTree.build(newItems).forEach { root.add(toTreeNode(it)) }
            model.reload()
            TreeUtil.expandAll(tree)
            val selected = TreeUtil.findNode(root) { (it.userObject as? HierarchyItem)?.isSelected == true }
            if (selected != null) {
                val path = TreePath(selected.path)
                tree.selectionPath = path
                tree.scrollPathToVisible(path)
            } else {
                tree.clearSelection()
            }
        } finally {
            updating = false
        }
    }

    private fun toTreeNode(node: HierarchyNode): DefaultMutableTreeNode =
        DefaultMutableTreeNode(node.item).apply { node.children.forEach { add(toTreeNode(it)) } }

    private fun selectedItem(): HierarchyItem? =
        (tree.lastSelectedPathComponent as? DefaultMutableTreeNode)?.userObject as? HierarchyItem

    /** Right-click selects the element under the mouse, so the menu's commands apply to it. */
    private fun installContextMenu(group: ActionGroup) {
        tree.addMouseListener(object : PopupHandler() {
            override fun invokePopup(comp: Component, x: Int, y: Int) {
                tree.getPathForLocation(x, y)?.takeIf { !tree.isPathSelected(it) }?.let { tree.selectionPath = it }
                val menu = ActionManager.getInstance().createActionPopupMenu(CONTEXT_MENU_PLACE, group)
                menu.setTargetComponent(tree)
                menu.component.show(comp, x, y)
            }
        })
    }

    /** Drag and drop: drop an element on another to make it the new parent. */
    private fun installDragToReparent() {
        tree.dragEnabled = true
        tree.dropMode = DropMode.ON
        tree.transferHandler = object : TransferHandler() {
            override fun getSourceActions(c: JComponent) = MOVE

            override fun createTransferable(c: JComponent): Transferable? {
                val item = selectedItem()?.takeIf { it.parentElementId != null } ?: return null
                return StringSelection(DRAG_PREFIX + item.elementId)
            }

            override fun canImport(support: TransferSupport): Boolean {
                if (!support.isDrop || !support.isDataFlavorSupported(DataFlavor.stringFlavor)) return false
                val source = draggedId(support) ?: return false
                val target = dropTarget(support) ?: return false
                return source != target.elementId
            }

            override fun importData(support: TransferSupport): Boolean {
                if (!canImport(support)) return false
                val source = draggedId(support) ?: return false
                val target = dropTarget(support) ?: return false
                controller?.session?.reparentElement(source, target.elementId)
                return true
            }

            private fun draggedId(support: TransferSupport): String? = try {
                (support.transferable.getTransferData(DataFlavor.stringFlavor) as? String)
                    ?.takeIf { it.startsWith(DRAG_PREFIX) }
                    ?.removePrefix(DRAG_PREFIX)
            } catch (_: Exception) {
                null
            }

            private fun dropTarget(support: TransferSupport): HierarchyItem? {
                val location = support.dropLocation as? JTree.DropLocation ?: return null
                return (location.path?.lastPathComponent as? DefaultMutableTreeNode)?.userObject as? HierarchyItem
            }
        }
    }

    private inner class ItemAction(
        text: String,
        description: String,
        icon: Icon,
        private val command: String,
        private val enabledFor: (HierarchyItem) -> Boolean,
    ) : DumbAwareAction(text, description, icon) {
        override fun getActionUpdateThread() = ActionUpdateThread.EDT

        override fun update(e: AnActionEvent) {
            e.presentation.isEnabled = controller?.isRunning == true && selectedItem()?.let(enabledFor) == true
        }

        override fun actionPerformed(e: AnActionEvent) {
            controller?.postCommand(command)
        }
    }

    /** A command on the designer selection, enabled by the selection snapshot (Unwrap, Grid rows and columns). */
    private inner class SelectionAction(
        text: String,
        private val command: String,
        private val enabledFor: (SelectionSnapshot) -> Boolean,
    ) : DumbAwareAction(text) {
        override fun getActionUpdateThread() = ActionUpdateThread.EDT

        override fun update(e: AnActionEvent) {
            e.presentation.isEnabled = controller?.isRunning == true && controller?.selection?.let(enabledFor) == true
        }

        override fun actionPerformed(e: AnActionEvent) {
            controller?.postCommand(command)
        }
    }

    /** The containers the designer accepts for the selection (`wrapContainers`). */
    private inner class WrapInGroup : ActionGroup(), DumbAware {
        init {
            templatePresentation.text = "Wrap In"
            templatePresentation.isPopupGroup = true
        }

        override fun getActionUpdateThread() = ActionUpdateThread.EDT

        override fun update(e: AnActionEvent) {
            e.presentation.isEnabled = controller?.isRunning == true && containers().isNotEmpty()
        }

        override fun getChildren(e: AnActionEvent?): Array<AnAction> = containers().map { container ->
            object : DumbAwareAction(container.displayName) {
                override fun actionPerformed(e: AnActionEvent) {
                    controller?.session?.wrapIn(container.controlType)
                }
            }
        }.toTypedArray()

        private fun containers() = controller?.selection?.wrapContainers.orEmpty()
    }

    private companion object {
        const val DRAG_PREFIX = "maui-designer-element:"
        const val CONTEXT_MENU_PLACE = "MauiDesignerHierarchyPopup"
    }
}
