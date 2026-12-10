using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace MauiDesigner.Host.Projects
{
    /// <summary>
    /// Whether a <c>.xaml</c> file belongs to a .NET MAUI project: its project file has
    /// <c>&lt;UseMaui&gt;true&lt;/UseMaui&gt;</c>, or its root element is in the MAUI XML
    /// namespace. The Rider plugin's <c>MauiProjectDetector</c> decides the same way.
    /// </summary>
    public static class MauiProjectDetector
    {
        public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

        private static readonly Regex UseMaui = new Regex(
            @"<UseMaui>\s*true\s*</UseMaui>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // IDE menus ask on every right-click; read each project file again only when it changes.
        private static readonly ConcurrentDictionary<string, (DateTime Stamp, bool IsMaui)> ProjectCache =
            new ConcurrentDictionary<string, (DateTime Stamp, bool IsMaui)>(StringComparer.OrdinalIgnoreCase);

        /// <param name="xamlPath">The <c>.xaml</c> file.</param>
        /// <param name="projectFile">Its project, if the IDE knows it.</param>
        public static bool IsMauiXaml(string xamlPath, string? projectFile)
        {
            if (!string.Equals(Path.GetExtension(xamlPath), ".xaml", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return projectFile is not null && IsMauiProject(projectFile) ||
                   HasMauiRootElement(xamlPath);
        }

        public static bool IsMauiProject(string projectFile)
        {
            try
            {
                DateTime stamp = File.GetLastWriteTimeUtc(projectFile);
                if (ProjectCache.TryGetValue(projectFile, out var cached) && cached.Stamp == stamp)
                {
                    return cached.IsMaui;
                }

                bool isMaui = UseMaui.IsMatch(File.ReadAllText(projectFile));
                ProjectCache[projectFile] = (stamp, isMaui);
                return isMaui;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Whether the file's first element is in the MAUI namespace.</summary>
        public static bool HasMauiRootElement(string xamlPath)
        {
            try
            {
                using var reader = XmlReader.Create(
                    xamlPath,
                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        return reader.NamespaceURI == MauiNamespace;
                    }
                }

                return false;
            }
            catch (Exception exception) when (
                exception is IOException || exception is UnauthorizedAccessException || exception is XmlException)
            {
                return false;
            }
        }
    }
}
