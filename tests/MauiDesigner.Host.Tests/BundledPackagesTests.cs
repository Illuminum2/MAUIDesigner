using MauiDesigner.Host.Manifests;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class BundledPackagesTests
    {
        private static ProjectControlManifest Project(params string[] bundledPackages)
        {
            var project = new ProjectControlManifest();
            foreach (var id in bundledPackages)
            {
                project.BundledPackages.Add(new RuntimePackageDefinition { Id = id, Version = "1.0.0" });
            }

            return project;
        }

        [Fact]
        public void A_project_without_the_toolkit_is_not_offered_its_controls()
        {
            Assert.False(BundledPackages.OffersControlsOf("CommunityToolkit.Maui", Project()));
        }

        [Fact]
        public void A_project_that_references_the_toolkit_is_offered_its_controls()
        {
            Assert.True(BundledPackages.OffersControlsOf("CommunityToolkit.Maui", Project("communitytoolkit.maui")));
        }

        [Fact]
        public void The_standalone_designer_offers_the_bundled_controls()
        {
            Assert.True(BundledPackages.OffersControlsOf("CommunityToolkit.Maui", project: null));
        }

        [Theory]
        [InlineData("Microsoft.Maui.Controls")]
        [InlineData("Syncfusion.Maui.Buttons")]
        public void Other_assemblies_are_always_offered(string assemblyName)
        {
            Assert.True(BundledPackages.OffersControlsOf(assemblyName, Project()));
            Assert.True(BundledPackages.OffersControlsOf(assemblyName, project: null));
        }
    }
}
