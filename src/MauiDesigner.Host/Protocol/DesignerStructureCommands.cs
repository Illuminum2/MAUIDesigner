using System.Collections.Generic;

namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// The structure commands (Wrap in, Unwrap, Grid rows and columns) a hierarchy row's
    /// context menu enables. The Rider plugin implements the same rule (<c>StructureCommands</c>).
    /// </summary>
    public sealed class DesignerStructureCommands
    {
        private DesignerStructureCommands(
            IReadOnlyList<DesignerWrapContainer> wrapContainers,
            bool canUnwrap,
            bool canEditGridRows,
            bool canEditGridColumns,
            bool canDeleteGridRow,
            bool canDeleteGridColumn)
        {
            WrapContainers = wrapContainers;
            CanUnwrap = canUnwrap;
            CanEditGridRows = canEditGridRows;
            CanEditGridColumns = canEditGridColumns;
            CanDeleteGridRow = canDeleteGridRow;
            CanDeleteGridColumn = canDeleteGridColumn;
        }

        public IReadOnlyList<DesignerWrapContainer> WrapContainers { get; }

        public bool CanUnwrap { get; }

        public bool CanEditGridRows { get; }

        public bool CanEditGridColumns { get; }

        public bool CanDeleteGridRow { get; }

        public bool CanDeleteGridColumn { get; }

        /// <summary>
        /// The commands for a right-clicked row. A row that belongs to a selection of several
        /// elements keeps that selection (<see cref="KeepsSelection"/>), so the selection
        /// snapshot applies. Any other row becomes the only selection, so the row's own
        /// capabilities apply: unlike the selection snapshot, they are already current while
        /// the designer has not yet answered the <c>selectElement</c> the right-click sent.
        /// <paramref name="wrapContainers"/> are those of the hierarchy snapshot that
        /// <paramref name="row"/> came from.
        /// </summary>
        public static DesignerStructureCommands ForRow(
            DesignerHierarchyItem row,
            DesignerSelectionSnapshot? selection,
            IReadOnlyList<DesignerWrapContainer> wrapContainers)
        {
            if (KeepsSelection(row, selection))
            {
                return new DesignerStructureCommands(
                    selection!.WrapContainers,
                    selection.CanUnwrap,
                    selection.CanEditGridRows,
                    selection.CanEditGridColumns,
                    selection.CanDeleteGridRow,
                    selection.CanDeleteGridColumn);
            }

            return new DesignerStructureCommands(
                row.CanWrap ? wrapContainers : new List<DesignerWrapContainer>(),
                row.CanUnwrap,
                row.CanEditGridRows,
                row.CanEditGridColumns,
                row.CanDeleteGridRow,
                row.CanDeleteGridColumn);
        }

        /// <summary>
        /// Whether right-clicking <paramref name="row"/> keeps the designer's selection: the row
        /// is one of several selected elements. Otherwise the right-click selects the row alone.
        /// </summary>
        public static bool KeepsSelection(DesignerHierarchyItem row, DesignerSelectionSnapshot? selection) =>
            row.IsSelected && selection is { SelectionCount: > 1 };
    }
}
