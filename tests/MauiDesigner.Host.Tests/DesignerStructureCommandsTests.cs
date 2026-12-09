using System.Collections.Generic;
using System.Linq;

using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>
    /// The hierarchy context menus of the IDE hosts are enabled for the right-clicked row, not
    /// from the selection snapshot, which still describes the selection before the click.
    /// </summary>
    public sealed class DesignerStructureCommandsTests
    {
        private static readonly List<DesignerWrapContainer> AllContainers = new List<DesignerWrapContainer>
        {
            new DesignerWrapContainer { ControlType = "Microsoft.Maui.Controls.Grid", DisplayName = "Grid" },
            new DesignerWrapContainer { ControlType = "Microsoft.Maui.Controls.Border", DisplayName = "Border" }
        };

        // The previous selection: a Border inside a Grid, which can be unwrapped and whose
        // Grid row can be deleted.
        private static readonly DesignerSelectionSnapshot BorderSelected = new DesignerSelectionSnapshot
        {
            SelectionCount = 1,
            ElementId = "border-1",
            CanUnwrap = true,
            WrapContainers = AllContainers,
            CanEditGridRows = true,
            CanEditGridColumns = true,
            CanDeleteGridRow = true
        };

        [Fact]
        public void An_unselected_row_offers_what_applies_to_it_not_to_the_previous_selection()
        {
            var label = new DesignerHierarchyItem { ElementId = "label-1", CanWrap = true };

            DesignerStructureCommands commands = DesignerStructureCommands.ForRow(label, BorderSelected, AllContainers);

            Assert.False(commands.CanUnwrap);
            Assert.False(commands.CanEditGridRows);
            Assert.False(commands.CanDeleteGridRow);
            Assert.Equal(new[] { "Grid", "Border" }, commands.WrapContainers.Select(container => container.DisplayName));
        }

        [Fact]
        public void A_row_that_cannot_be_wrapped_offers_no_containers()
        {
            var root = new DesignerHierarchyItem { ElementId = "root", CanWrap = false };

            Assert.Empty(DesignerStructureCommands.ForRow(root, BorderSelected, AllContainers).WrapContainers);
        }

        [Fact]
        public void A_row_of_a_selection_of_several_keeps_it_and_offers_the_selections_commands()
        {
            var selection = new DesignerSelectionSnapshot
            {
                SelectionCount = 2,
                WrapContainers = new List<DesignerWrapContainer> { AllContainers[0] }
            };
            var row = new DesignerHierarchyItem { ElementId = "label-1", IsSelected = true, CanWrap = true, CanUnwrap = true };

            Assert.True(DesignerStructureCommands.KeepsSelection(row, selection));
            DesignerStructureCommands commands = DesignerStructureCommands.ForRow(row, selection, AllContainers);
            Assert.False(commands.CanUnwrap);
            Assert.Equal("Grid", Assert.Single(commands.WrapContainers).DisplayName);
        }

        [Fact]
        public void The_single_selected_row_and_rows_without_a_selection_offer_their_own_commands()
        {
            var row = new DesignerHierarchyItem { ElementId = "border-1", IsSelected = true, CanUnwrap = true, CanDeleteGridColumn = true };

            Assert.False(DesignerStructureCommands.KeepsSelection(row, BorderSelected));
            Assert.True(DesignerStructureCommands.ForRow(row, BorderSelected, AllContainers).CanDeleteGridColumn);
            Assert.True(DesignerStructureCommands.ForRow(row, null, AllContainers).CanUnwrap);
        }
    }
}
