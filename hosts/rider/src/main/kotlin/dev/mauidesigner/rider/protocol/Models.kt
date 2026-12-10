// SPDX-License-Identifier: GPL-3.0-only
// Snapshot types of docs/PROTOCOL.md (.NET: src/MauiDesigner.Host/Protocol/DesignerProtocol.cs).
package dev.mauidesigner.rider.protocol

data class ToolboxItem(
    val controlType: String,
    val displayName: String,
    val category: String,
)

data class PropertySnapshot(
    val name: String,
    val value: String?,
    val valueType: String = "System.String",
    val category: String = "",
    val isReadOnly: Boolean = false,
    val enumValues: List<String>? = null,
    // Whether the XAML sets the property; null from designers that predate the field.
    val isSet: Boolean? = null,
    // The value an unset property has, if known.
    val defaultValue: String? = null,
) {
    /** Designers without [isSet] sent a value only for set properties (and Grid.* defaults). */
    val isSetOrLegacy: Boolean get() = isSet ?: (value != null)

    /** What a properties view shows: the XAML value, or the default when unset. */
    val displayValue: String? get() = if (isSetOrLegacy) value else defaultValue ?: value
}

data class SelectionSnapshot(
    val selectionCount: Int,
    val elementId: String?,
    val displayName: String,
    val properties: List<PropertySnapshot>,
    val canUndo: Boolean,
    val canRedo: Boolean,
    val canCopy: Boolean,
    val canCut: Boolean,
    val canPaste: Boolean,
    val canDuplicate: Boolean,
    val canDelete: Boolean,
    // Structure commands; designers that predate them send none, which reads as false/empty.
    val canUnwrap: Boolean = false,
    val wrapContainers: List<WrapContainer> = emptyList(),
    val canEditGridRows: Boolean = false,
    val canEditGridColumns: Boolean = false,
    val canDeleteGridRow: Boolean = false,
    val canDeleteGridColumn: Boolean = false,
)

/** A container `wrapIn` accepts for the current selection. */
data class WrapContainer(
    val controlType: String,
    val displayName: String,
)

data class HierarchyItem(
    val elementId: String,
    val parentElementId: String?,
    val displayName: String,
    val depth: Int,
    val childCount: Int,
    val isSelected: Boolean,
    val canMoveUp: Boolean,
    val canMoveDown: Boolean,
    val canDelete: Boolean,
)

/** Same rules as `DesignerToolboxCategories` in src/MauiDesigner.Host. */
object ToolboxCategories {
    fun normalize(category: String?): String =
        if (category.isNullOrBlank()) "Other" else category.trim()

    fun order(category: String?): Int = when (normalize(category)) {
        "Layouts" -> 0
        "Input" -> 1
        "Display" -> 2
        "Data and collections" -> 3
        else -> 4
    }
}
