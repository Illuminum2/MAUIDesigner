using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class DesignerToolboxCategoriesTests
    {
        [Theory]
        [InlineData("Layouts", "MAUI Designer \u2013 Layouts")]
        [InlineData(" Input ", "MAUI Designer \u2013 Input")]
        [InlineData("", "MAUI Designer \u2013 Other")]
        public void Builds_distinct_visual_studio_tab_names(
            string category,
            string expected)
        {
            Assert.Equal(expected, DesignerToolboxCategories.TabName(category));
        }

        [Fact]
        public void Names_the_tabs_of_earlier_versions_for_cleanup()
        {
            Assert.Equal("MAUI - Layouts", DesignerToolboxCategories.LegacyTabName("Layouts"));
            Assert.NotEqual(
                DesignerToolboxCategories.LegacyTabName("Layouts"),
                DesignerToolboxCategories.TabName("Layouts"));
        }

        [Fact]
        public void Places_primary_maui_categories_before_custom_categories()
        {
            Assert.True(
                DesignerToolboxCategories.Order("Layouts") <
                DesignerToolboxCategories.Order("Input"));
            Assert.True(
                DesignerToolboxCategories.Order("Input") <
                DesignerToolboxCategories.Order("Third party"));
        }
    }
}
