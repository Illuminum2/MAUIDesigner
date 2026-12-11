using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// The editor caption of a Visual Studio designer tab, which Visual Studio shows after the
    /// file name. Tabs of equally named files from different projects (two apps'
    /// <c>MainPage.xaml</c>) would look alike, so those name their project.
    /// </summary>
    public static class DesignerTabCaptions
    {
        public const string Plain = " [Designer]";

        /// <param name="tab">The tab's document path and project name (<c>null</c> if unknown).</param>
        /// <param name="openTabs">Every open designer tab, <paramref name="tab"/> included.</param>
        public static string For(
            (string DocumentPath, string? ProjectName) tab,
            IEnumerable<(string DocumentPath, string? ProjectName)> openTabs)
        {
            string fileName = Path.GetFileName(tab.DocumentPath);
            bool fileNameIsShared = tab.ProjectName is not null && openTabs.Any(other =>
                string.Equals(Path.GetFileName(other.DocumentPath), fileName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(other.ProjectName, tab.ProjectName, StringComparison.OrdinalIgnoreCase));
            return fileNameIsShared ? $" ({tab.ProjectName}){Plain}" : Plain;
        }
    }
}
