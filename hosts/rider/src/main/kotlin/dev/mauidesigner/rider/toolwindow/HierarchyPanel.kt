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
import dev.mauidesigner.rider.protocol.StructureCommands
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

    /** The structure commands of the row the open context menu was opened for. */
    private var menuCommands: StructureCommands? = null

    override val component: JComponent

    init {
        tree.isRootVisible = false
        tree.showsRootHandles = true
        tree.cellRenderer = object : ColoredTreeCellRenderer() {
            override fun customizeCellRenderer(
                tree: JTree, value: Any?, selected: Boolean, expanded: Boolean, leaf: Boolean, row: Int, hasFocus: Boolean,
            ) {
                val item = (value as? DefaultMutableTreeNode)?.userObject as? HierarchyItem ?: return
                icon = AllIcons.Nodes.Tag
                append(item.displayName, if (item.isSelected) SimpleTextAttributes.REGULAR_BOLD_ATTRIBUTES else SimpleTextAttributes.REGULAR_ATTRIBUTES)
                // The x:Name, as Scene Builder shows the fx:id next to the type.
                item.name?.let { append("  $it", SimpleTextAttributes.GRAYED_ATTRIBUTES) }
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
            StructureAction("Unwrap", Commands.UNWRAP) { it.canUnwrap },
            DefaultActionGroup("Grid", true).apply {
                add(StructureAction("Insert Row Above", Commands.INSERT_ROW_ABOVE) { it.canEditGridRows })
                add(StructureAction("Insert Row Below", Commands.INSERT_ROW_BELOW) { it.canEditGridRows })
                add(StructureAction("Insert Column Before", Commands.INSERT_COLUMN_BEFORE) { it.canEditGridColumns })
                add(StructureAction("Insert Column After", Commands.INSERT_COLUMN_AFTER) { it.canEditGridColumns })
                addSeparator()
                add(StructureAction("Delete Row", Commands.DELETE_ROW) { it.canDeleteGridRow })
                add(StructureAction("Delete Column", Commands.DELETE_COLUMN) { it.canDeleteGridColumn })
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
        tree.emptyText.text = emptyStateText(controller, "The page is empty")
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

    /**
     * Right-click selects the element under the mouse, so the menu's commands apply to it,
     * unless it is one of several selected elements: then the selection stays and the commands
     * apply to all of it. The menu is enabled for that row ([StructureCommands.forRow]), not
     * from the selection snapshot, which still describes the previous selection.
     */
    private fun installContextMenu(group: ActionGroup) {
        tree.addMouseListener(object : PopupHandler() {
            override fun invokePopup(comp: Component, x: Int, y: Int) {
                val selection = controller?.selection
                val path = tree.getPathForLocation(x, y)
                val clicked = (path?.lastPathComponent as? DefaultMutableTreeNode)?.userObject as? HierarchyItem
                if (path != null && clicked != null && !tree.isPathSelected(path) &&
                    !StructureCommands.keepsSelection(clicked, selection)
                ) {
                    tree.selectionPath = path
                }
                menuCommands = (clicked ?: selectedItem())?.let {
                    StructureCommands.forRow(it, selection, controller?.hierarchyWrapContainers.orEmpty())
                }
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

    /** A structure command on the designer selection (Unwrap, Grid rows and columns), enabled by [menuCommands]. */
    private inner class StructureAction(
        text: String,
        private val command: String,
        private val enabledFor: (StructureCommands) -> Boolean,
    ) : DumbAwareAction(text) {
        override fun getActionUpdateThread() = ActionUpdateThread.EDT

        override fun update(e: AnActionEvent) {
            e.presentation.isEnabled = controller?.isRunning == true && menuCommands?.let(enabledFor) == true
        }

        override fun actionPerformed(e: AnActionEvent) {
            controller?.postCommand(command)
        }
    }

    /** The containers the designer accepts for the menu's row ([menuCommands]). */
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

        private fun containers() = menuCommands?.wrapContainers.orEmpty()
    }

    private companion object {
        const val DRAG_PREFIX = "maui-designer-element:"
        const val CONTEXT_MENU_PLACE = "MauiDesignerHierarchyPopup"
    }
}
