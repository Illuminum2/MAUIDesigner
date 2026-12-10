using System;
using System.IO;

using MauiDesigner.Host.Projects;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>Decides where Visual Studio offers "Open in MAUI Designer".</summary>
    public sealed class MauiProjectDetectorTests : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "maui-designer-detector-" + Guid.NewGuid().ToString("N"));

        public MauiProjectDetectorTests() => Directory.CreateDirectory(_root);

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private string Write(string name, string text)
        {
            var path = Path.Combine(_root, name);
            File.WriteAllText(path, text);
            return path;
        }

        [Fact]
        public void A_project_with_use_maui_is_a_maui_project()
        {
            var project = Write("App.csproj", "<Project><PropertyGroup><UseMaui> true </UseMaui></PropertyGroup></Project>");
            var page = Write("MainPage.xaml", "<Page xmlns=\"http://example.com\" />");

            Assert.True(MauiProjectDetector.IsMauiProject(project));
            Assert.True(MauiProjectDetector.IsMauiXaml(page, project));
        }

        [Fact]
        public void A_wpf_page_in_a_wpf_project_is_not_maui_xaml()
        {
            var project = Write("Wpf.csproj", "<Project><PropertyGroup><UseWPF>true</UseWPF></PropertyGroup></Project>");
            var window = Write(
                "MainWindow.xaml",
                "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" />");

            Assert.False(MauiProjectDetector.IsMauiXaml(window, project));
        }

        [Fact]
        public void The_maui_namespace_decides_without_a_maui_project_file()
        {
            var page = Write(
                "Shared.xaml",
                "<?xml version=\"1.0\"?>\n<!-- page -->\n<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" />");

            Assert.True(MauiProjectDetector.IsMauiXaml(page, projectFile: null));
        }

        [Fact]
        public void Only_xaml_files_and_readable_files_count()
        {
            var project = Write("App.csproj", "<Project><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>");

            Assert.False(MauiProjectDetector.IsMauiXaml(Write("App.cs", "class App {}"), project));
            Assert.False(MauiProjectDetector.IsMauiProject(Path.Combine(_root, "Missing.csproj")));
            Assert.False(MauiProjectDetector.HasMauiRootElement(Write("Broken.xaml", "<ContentPage")));
        }

        [Fact]
        public void A_changed_project_file_is_read_again()
        {
            var project = Write("App.csproj", "<Project />");
            Assert.False(MauiProjectDetector.IsMauiProject(project));

            File.WriteAllText(project, "<Project><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>");
            File.SetLastWriteTimeUtc(project, DateTime.UtcNow.AddMinutes(1));

            Assert.True(MauiProjectDetector.IsMauiProject(project));
        }
    }
}
