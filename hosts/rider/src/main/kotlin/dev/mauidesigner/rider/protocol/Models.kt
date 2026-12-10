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

/** A container `wrapIn` accepts for the selection (or, in a hierarchy snapshot, for a single element). */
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
    /** The element's `x:Name`, if it has one. */
    val name: String? = null,
    // The structure commands as they apply when this element alone is selected; designers
    // that predate them send none, which reads as false.
    val canWrap: Boolean = false,
    val canUnwrap: Boolean = false,
    val canEditGridRows: Boolean = false,
    val canEditGridColumns: Boolean = false,
    val canDeleteGridRow: Boolean = false,
    val canDeleteGridColumn: Boolean = false,
)

/**
 * The structure commands (Wrap In, Unwrap, Grid rows and columns) a hierarchy row's context
 * menu enables. Same rule as `DesignerStructureCommands` in src/MauiDesigner.Host.
 */
data class StructureCommands(
    val wrapContainers: List<WrapContainer>,
    val canUnwrap: Boolean,
    val canEditGridRows: Boolean,
    val canEditGridColumns: Boolean,
    val canDeleteGridRow: Boolean,
    val canDeleteGridColumn: Boolean,
) {
    companion object {
        /**
         * The commands for a right-clicked [row]. A row that belongs to a selection of several
         * elements keeps that selection ([keepsSelection]), so the selection snapshot applies.
         * Any other row becomes the only selection, so its own capabilities apply: unlike the
         * selection snapshot, they are current before the designer answers the `selectElement`
         * the right-click sent. [wrapContainers] come from the hierarchy snapshot of [row].
         */
        fun forRow(row: HierarchyItem, selection: SelectionSnapshot?, wrapContainers: List<WrapContainer>): StructureCommands =
            if (selection != null && keepsSelection(row, selection)) {
                StructureCommands(
                    selection.wrapContainers, selection.canUnwrap, selection.canEditGridRows,
                    selection.canEditGridColumns, selection.canDeleteGridRow, selection.canDeleteGridColumn,
                )
            } else {
                StructureCommands(
                    if (row.canWrap) wrapContainers else emptyList(), row.canUnwrap, row.canEditGridRows,
                    row.canEditGridColumns, row.canDeleteGridRow, row.canDeleteGridColumn,
                )
            }

        /** Whether right-clicking [row] keeps the designer's selection: the row is one of several selected elements. */
        fun keepsSelection(row: HierarchyItem, selection: SelectionSnapshot?): Boolean =
            row.isSelected && (selection?.selectionCount ?: 0) > 1
    }
}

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

/**
 * A ViewModel type or member to show in the source (`designer.revealSymbol`). A host navigates
 * to the first of [sourceMemberName], [memberName] and the type itself that it finds.
 */
data class Symbol(
    /** Metadata name of the declaring type: `Namespace.Outer+Inner`, generic types with their arity (``Namespace.Box`1``). */
    val typeName: String,
    val assemblyName: String? = null,
    /** The member as bindings name it (`SaveCommand`); none for the type itself. */
    val memberName: String? = null,
    /** For a CommunityToolkit.Mvvm generated member, the `[ObservableProperty]` field or property or `[RelayCommand]` method. */
    val sourceMemberName: String? = null,
    /** A [SymbolKinds] value. */
    val sourceMemberKind: String? = null,
)

object SymbolKinds {
    const val FIELD = "field"
    const val PROPERTY = "property"
    const val METHOD = "method"
}

/** How a host finds a [Symbol] in C# source; same rules as `DesignerSymbols` in src/MauiDesigner.Host. */
object DesignerSymbols {
    /** The type's name as C# source writes it: `Ns.Outer.Inner` for `Ns.Outer+Inner`, `Ns.Box` for ``Ns.Box`1``. */
    fun sourceTypeName(typeName: String): String =
        typeName.split('+').joinToString(".") { it.substringBefore('`') }

    /** The member names to look for, in order: the source member, then the member itself. */
    fun memberCandidates(symbol: Symbol): List<String> =
        listOfNotNull(symbol.sourceMemberName, symbol.memberName).filter { it.isNotBlank() }.distinct()
}

/** A binding problem of the document (`designer.diagnostics`), at `[start, end)` of the text the designer last had. */
data class BindingDiagnostic(
    /** The designer's code, such as `UnknownMember` or `TypeMismatch` (docs/mvvm.md section 7). */
    val code: String,
    /** `error`, `warning` or `info`. */
    val severity: String,
    val message: String,
    val start: Int,
    val end: Int,
)
