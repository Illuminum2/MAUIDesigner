// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.toolwindow

import dev.mauidesigner.rider.protocol.HierarchyItem

class HierarchyNode(val item: HierarchyItem) {
    val children = mutableListOf<HierarchyNode>()
}

object HierarchyTree {
    /**
     * Builds the tree from the designer's flat, depth-ordered list. `parentElementId` is
     * used when it names an earlier item; otherwise the depth decides (upstream indents by depth).
     */
    fun build(items: List<HierarchyItem>): List<HierarchyNode> {
        val roots = mutableListOf<HierarchyNode>()
        val byId = HashMap<String, HierarchyNode>()
        val stack = ArrayList<HierarchyNode>()
        for (item in items) {
            val node = HierarchyNode(item)
            while (stack.isNotEmpty() && stack.last().item.depth >= item.depth) stack.removeAt(stack.size - 1)
            val parent = item.parentElementId?.let(byId::get) ?: stack.lastOrNull()
            if (parent == null) roots += node else parent.children += node
            byId[item.elementId] = node
            stack += node
        }
        return roots
    }
}
