using System;

namespace MauiDesigner.Host.Protocol
{
    public static class DesignerToolboxCategories
    {
        public static string Normalize(string? category) =>
            string.IsNullOrWhiteSpace(category) ? "Other" : category!.Trim();

        /// <summary>
        /// The Visual Studio toolbox tab of a category. The prefix keeps the designer's tabs
        /// apart from Visual Studio's own .NET MAUI tab, whose items the designer cannot use.
        /// </summary>
        public static string TabName(string? category) =>
            "MAUI Designer \u2013 " + Normalize(category);

        /// <summary>The tab name of earlier versions, so they can remove leftover tabs.</summary>
        public static string LegacyTabName(string? category) =>
            "MAUI - " + Normalize(category);

        public static int Order(string? category)
        {
            switch (Normalize(category))
            {
                case "Layouts":
                    return 0;
                case "Input":
                    return 1;
                case "Display":
                    return 2;
                case "Data and collections":
                    return 3;
                default:
                    return 4;
            }
        }
    }
}
