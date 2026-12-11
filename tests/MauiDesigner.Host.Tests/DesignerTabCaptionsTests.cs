using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class DesignerTabCaptionsTests
    {
        private static readonly (string, string?) ShopMainPage = ("/src/Shop/MainPage.xaml", "Shop");
        private static readonly (string, string?) AdminMainPage = ("/src/Admin/MainPage.xaml", "Admin");
        private static readonly (string, string?) ShopDetailsPage = ("/src/Shop/DetailsPage.xaml", "Shop");

        [Fact]
        public void A_tab_whose_file_name_is_unique_is_plain()
        {
            Assert.Equal(
                " [Designer]",
                DesignerTabCaptions.For(ShopMainPage, new[] { ShopMainPage, ShopDetailsPage }));
        }

        [Fact]
        public void Tabs_of_equally_named_files_from_different_projects_name_their_project()
        {
            var openTabs = new[] { ShopMainPage, AdminMainPage, ShopDetailsPage };

            Assert.Equal(" (Shop) [Designer]", DesignerTabCaptions.For(ShopMainPage, openTabs));
            Assert.Equal(" (Admin) [Designer]", DesignerTabCaptions.For(AdminMainPage, openTabs));
            Assert.Equal(" [Designer]", DesignerTabCaptions.For(ShopDetailsPage, openTabs));
        }

        [Fact]
        public void File_names_are_compared_ignoring_case()
        {
            (string, string?) adminMainPage = ("/src/Admin/mainpage.xaml", "Admin");

            Assert.Equal(
                " (Shop) [Designer]",
                DesignerTabCaptions.For(ShopMainPage, new[] { ShopMainPage, adminMainPage }));
        }

        [Fact]
        public void A_project_name_that_would_not_tell_the_tabs_apart_is_left_out()
        {
            (string, string?) otherShopMainPage = ("/src/Shop/Views/MainPage.xaml", "Shop");
            (string, string?) unknownProject = ("/tmp/MainPage.xaml", null);

            Assert.Equal(
                " [Designer]",
                DesignerTabCaptions.For(ShopMainPage, new[] { ShopMainPage, otherShopMainPage }));
            Assert.Equal(
                " [Designer]",
                DesignerTabCaptions.For(unknownProject, new[] { unknownProject, ShopMainPage }));
        }
    }
}
