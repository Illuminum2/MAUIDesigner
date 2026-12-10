using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using MauiDesigner.App.Common;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;
using Microsoft.Maui.Controls.Xaml;

namespace MauiDesigner.App.Preview;

/// <summary>
/// The resources of the project whose page is designed, for the canvas and the preview: the
/// resources of its <c>App.xaml</c> with their merged dictionaries (<c>Resources/Styles/Colors.xaml</c>
/// and <c>Styles.xaml</c> in the template) and the page's own, so that <c>{StaticResource}</c>,
/// <c>{DynamicResource}</c> and implicit styles work; and its images (<c>MauiImage</c>), from
/// the build's resized PNGs or the source files. What cannot be resolved is reported as a
/// warning in the status bar and on stderr.
/// </summary>
/// <remarks>
/// Each resource is inflated on its own with MAUI's runtime XAML loader, into one dictionary
/// in the order MAUI merges them (later ones win), so a resource can refer to those before it
/// and one that cannot be loaded (a type of the project's own, which the designer does not
/// load) costs only itself.
/// </remarks>
public sealed class ProjectResources
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];

    private readonly DesignerStatus _status;
    private readonly List<string> _pendingWarnings = [];
    private readonly HashSet<string> _reportedWarnings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageSource?> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Style? Project, Style Designer), Style> _neutralStyles = [];
    private ResourceDictionary _application = new();
    private string? _projectFile;
    private string[] _resizedImageFolders = [];

    public ProjectResources(DesignerStatus status)
    {
        _status = status;
    }

    /// <summary>The project's folder, or null without a project.</summary>
    public string? ProjectDirectory => _projectFile is null ? null : Path.GetDirectoryName(_projectFile);

    /// <summary>
    /// Uses the resources of <paramref name="projectFile"/>; reloads them when <paramref name="reload"/>
    /// (the project was built again). Returns whether anything changed, so the canvas renders again.
    /// </summary>
    public bool UseProject(string? projectFile, bool reload = false)
    {
        if (!reload && string.Equals(projectFile, _projectFile, StringComparison.Ordinal))
        {
            return false;
        }

        _projectFile = projectFile;
        _application = new ResourceDictionary();
        _images.Clear();
        _neutralStyles.Clear();
        _reportedWarnings.Clear();
        _resizedImageFolders = FindResizedImageFolders();
        if (ProjectDirectory is { } directory && FindApplicationXaml(directory) is { } appXaml)
        {
            LoadApplication(appXaml);
        }

        return true;
    }

    /// <summary>
    /// The resources a page renders with: the application's and those the page declares in
    /// its <c>&lt;ContentPage.Resources&gt;</c>. Put them on the rendered root view.
    /// </summary>
    public ResourceDictionary CreateScope(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var scope = new ResourceDictionary();
        scope.MergedDictionaries.Add(_application);
        IEnumerable<XamlSyntaxFragment> wrapperContent = document.XamlMetadata is { } metadata
            ? metadata.BeforeContent.Concat(metadata.AfterContent)
            : [];
        foreach (XamlSyntaxFragment fragment in wrapperContent.Concat(document.Root.PreservedContent))
        {
            if (TryParse(fragment.Xml, out XElement? element) &&
                element!.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal))
            {
                LoadResourcesProperty(scope, element, ProjectDirectory, "the page");
            }
        }

        return scope;
    }

    /// <summary>
    /// The value of a <c>{StaticResource Key}</c> or <c>{DynamicResource Key}</c> for a property of
    /// <paramref name="targetType"/>; false (with a warning when the key is missing) for other markup.
    /// </summary>
    public bool TryResolveResource(string markup, Type targetType, ResourceDictionary scope, out object? value)
    {
        value = null;
        if (!MarkupExtension.TryParse(markup, out MarkupExtension? extension) ||
            extension!.Name is not ("StaticResource" or "DynamicResource") ||
            (extension.Positional(0) ?? extension.Named("Key"))?.Text is not { Length: > 0 } key)
        {
            return false;
        }

        if (!scope.TryGetValue(key, out object? resource))
        {
            Warn($"The resource '{key}' is not in the project's resources (App.xaml and the page).");
            return false;
        }

        if (TryConvertResource(resource, targetType, out value))
        {
            return true;
        }

        Warn($"The resource '{key}' is a {resource?.GetType().Name ?? "null"}, not a {targetType.Name}.");
        return false;
    }

    /// <summary>
    /// The image a file name such as <c>dotnet_bot.png</c> refers to: the PNG the build resized
    /// from the project's <c>MauiImage</c>, else its source file, else (an SVG the build has not
    /// rasterized yet, or a missing file) a placeholder. Null for URIs and absolute paths.
    /// </summary>
    public ImageSource? ResolveImage(string text)
    {
        string name = text.Trim();
        if (name.Length == 0 ||
            name.Contains("://", StringComparison.Ordinal) ||
            Path.IsPathRooted(name) ||
            name.StartsWith('{'))
        {
            return null;
        }

        if (ProjectDirectory is null)
        {
            Warn($"The image '{name}' cannot be shown: the page belongs to no project.");
            return null;
        }

        if (!_images.TryGetValue(name, out ImageSource? image))
        {
            image = FindImage(name);
            _images[name] = image;
        }

        return image;
    }

    /// <summary>
    /// Gives <paramref name="view"/> the project's implicit style for its type, from
    /// <paramref name="scope"/>, as its <see cref="VisualElement.Style"/>; and keeps the designer's
    /// own implicit styles (its Resources/Styles, which MAUI finds in the application's resources)
    /// off the page: what the designer's style sets and the project's does not is set back to
    /// MAUI's default, so the control looks as it does in the app.
    /// </summary>
    public void ApplyImplicitStyle(VisualElement view, ResourceDictionary scope)
    {
        Style? project = FindImplicitStyle(view.GetType(), scope);
        Style? designer = Application.Current?.Resources is { } designerResources
            ? FindImplicitStyle(view.GetType(), designerResources)
            : null;
        if (designer is null)
        {
            if (project is not null)
            {
                view.Style = project;
            }

            return;
        }

        if (!_neutralStyles.TryGetValue((project, designer), out Style? style))
        {
            style = NeutralStyle(project, designer);
            _neutralStyles[(project, designer)] = style;
        }

        view.Style = style;
    }

    private static Style? FindImplicitStyle(Type viewType, ResourceDictionary resources)
    {
        for (Type? type = viewType; type is not null && type != typeof(object); type = type.BaseType)
        {
            // An implicit style is keyed by its target type's full name.
            if (resources.TryGetValue(type.FullName!, out object? found) &&
                found is Style style &&
                (type == viewType || style.ApplyToDerivedTypes))
            {
                return style;
            }
        }

        return null;
    }

    /// <summary>The project's style, with MAUI's defaults for what only the designer's style sets.</summary>
    private static Style NeutralStyle(Style? project, Style designer)
    {
        var projectProperties = new HashSet<BindableProperty>(Setters(project).Select(setter => setter.Property));
        var style = new Style(project?.TargetType ?? designer.TargetType) { BasedOn = project };
        foreach (BindableProperty property in Setters(designer).Select(setter => setter.Property).Distinct())
        {
            if (!projectProperties.Contains(property))
            {
                style.Setters.Add(new Setter
                {
                    Property = property,
                    Value = property == VisualStateManager.VisualStateGroupsProperty ? new VisualStateGroupList() : property.DefaultValue
                });
            }
        }

        return style;
    }

    private static IEnumerable<Setter> Setters(Style? style)
    {
        for (; style is not null; style = style.BasedOn)
        {
            foreach (Setter setter in style.Setters.Where(setter => setter.Property is not null))
            {
                yield return setter;
            }
        }
    }

    /// <summary>Whether the view's style, or else the implicit style for its type in <paramref name="scope"/>, sets the property.</summary>
    public static bool StyleSets(VisualElement view, string propertyName, ResourceDictionary scope)
    {
        Style? style = view.Style ??
            (scope.TryGetValue(view.GetType().FullName!, out object? implicitStyle) ? implicitStyle as Style : null);
        for (; style is not null; style = style.BasedOn)
        {
            if (style.Setters.Any(setter => setter.Property?.PropertyName == propertyName))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether anything of the project could not be resolved since it was loaded.</summary>
    public bool HasWarnings => _reportedWarnings.Count > 0;

    /// <summary>Shows the warnings since the last call in the status bar; true when there were any.</summary>
    public bool ReportWarnings()
    {
        if (_pendingWarnings.Count == 0)
        {
            return false;
        }

        _status.Warning(_pendingWarnings.Count == 1
            ? _pendingWarnings[0]
            : $"{_pendingWarnings[0]} (and {_pendingWarnings.Count - 1} more resource warnings; see the log)");
        _pendingWarnings.Clear();
        return true;
    }

    private void Warn(string message)
    {
        if (_reportedWarnings.Add(message))
        {
            Console.Error.WriteLine($"MAUI Designer: {message}");
            _pendingWarnings.Add(message);
        }
    }

    private void LoadApplication(string appXaml)
    {
        if (!TryLoadFile(appXaml, out XElement? root))
        {
            return;
        }

        XElement? resources = root!.Elements()
            .FirstOrDefault(element => element.Name.LocalName == $"{root.Name.LocalName}.Resources");
        if (resources is not null)
        {
            LoadResourcesProperty(_application, resources, Path.GetDirectoryName(appXaml), Path.GetFileName(appXaml));
        }
    }

    /// <summary>Loads a <c>Owner.Resources</c> property element: one dictionary, or the resources themselves.</summary>
    private void LoadResourcesProperty(ResourceDictionary target, XElement resources, string? folder, string origin)
    {
        XElement[] content = resources.Elements().ToArray();
        if (content is [{ Name.LocalName: "ResourceDictionary" } dictionary])
        {
            LoadDictionary(target, dictionary, folder, origin);
            return;
        }

        foreach (XElement entry in content)
        {
            LoadEntry(target, entry, origin);
        }
    }

    private void LoadDictionary(ResourceDictionary target, XElement dictionary, string? folder, string origin)
    {
        if (dictionary.Attribute("Source")?.Value is { } source)
        {
            LoadDictionaryFile(target, source, folder, origin);
        }

        foreach (XElement merged in dictionary.Elements()
                     .Where(element => element.Name.LocalName == "ResourceDictionary.MergedDictionaries")
                     .Elements())
        {
            LoadDictionary(target, merged, folder, origin);
        }

        foreach (XElement entry in dictionary.Elements().Where(element => !element.Name.LocalName.Contains('.', StringComparison.Ordinal)))
        {
            LoadEntry(target, entry, origin);
        }
    }

    private void LoadDictionaryFile(ResourceDictionary target, string source, string? folder, string origin)
    {
        // "Resources/Styles/Colors.xaml", relative to the referring file; "/..." from the project; ";assembly=" ignored.
        string relative = source.Split(';')[0].Trim();
        string? path = relative.StartsWith('/')
            ? ProjectDirectory is { } project ? Path.Combine(project, relative.TrimStart('/')) : null
            : folder is null ? null : Path.Combine(folder, relative);
        if (path is null || !File.Exists(path))
        {
            Warn($"The resource dictionary '{source}' in {origin} was not found.");
            return;
        }

        if (TryLoadFile(path, out XElement? root))
        {
            LoadDictionary(target, root!, Path.GetDirectoryName(path), Path.GetFileName(path));
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The designer is not trimmed (MtouchLink=None); it inflates XAML at run time.")]
    private void LoadEntry(ResourceDictionary target, XElement entry, string origin)
    {
        if (entry.Name.LocalName.Contains('.', StringComparison.Ordinal))
        {
            return;
        }

        // The entry alone in a dictionary, with the namespace declarations in scope where it was.
        var wrapper = new XElement(XName.Get("ResourceDictionary", XamlImplicitNamespaces.MauiNamespace));
        foreach (XAttribute declaration in entry.AncestorsAndSelf()
                     .SelectMany(element => element.Attributes())
                     .Where(attribute => attribute.IsNamespaceDeclaration)
                     .DistinctBy(attribute => attribute.Name))
        {
            wrapper.SetAttributeValue(declaration.Name, declaration.Value);
        }

        wrapper.Add(new XElement(entry));
        string? key = entry.Attribute(XName.Get("Key", XamlImplicitNamespaces.XamlLanguageNamespace))?.Value;
        if (key is not null && target.ContainsKey(key))
        {
            // A later dictionary overrides an earlier one.
            target.Remove(key);
        }

        try
        {
            target.LoadFromXaml(wrapper.ToString(SaveOptions.DisableFormatting));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            string name = key is null ? $"<{entry.Name.LocalName}>" : $"'{key}'";
            Warn($"The resource {name} in {origin} could not be loaded: {(exception.InnerException ?? exception).Message}");
        }
    }

    private bool TryLoadFile(string path, out XElement? root)
    {
        try
        {
            root = XamlImplicitNamespaces.Parse(File.ReadAllText(path)).Root;
            return root is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            Warn($"{Path.GetFileName(path)} could not be read: {exception.Message}");
            root = null;
            return false;
        }
    }

    private static bool TryParse(string xml, out XElement? element)
    {
        try
        {
            element = XElement.Parse(xml);
            return true;
        }
        catch (XmlException)
        {
            element = null;
            return false;
        }
    }

    private static bool TryConvertResource(object? resource, Type targetType, out object? value)
    {
        value = resource;
        if (resource is null ? !targetType.IsValueType : targetType.IsInstanceOfType(resource))
        {
            return true;
        }

        // OnPlatform<T> and OnIdiom<T> convert to T implicitly.
        MethodInfo? conversion = resource?.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(method => method.Name == "op_Implicit" && targetType.IsAssignableFrom(method.ReturnType));
        if (conversion is not null)
        {
            value = conversion.Invoke(null, [resource]);
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>The project's <c>App.xaml</c>: by that name in the project folder, else the XAML whose root is an Application.</summary>
    private static string? FindApplicationXaml(string directory)
    {
        string conventional = Path.Combine(directory, "App.xaml");
        if (File.Exists(conventional))
        {
            return conventional;
        }

        return ProjectFiles(directory, "*.xaml").FirstOrDefault(path =>
        {
            try
            {
                using XmlReader reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
                return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "Application";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
            {
                return false;
            }
        });
    }

    private ImageSource? FindImage(string name)
    {
        string baseName = Path.GetFileNameWithoutExtension(name);
        if (FindResizedImage(baseName) is { } resized)
        {
            return ImageSource.FromFile(resized);
        }

        string[] sources = ProjectFiles(ProjectDirectory!, baseName + ".*")
            .Where(path => string.Equals(Path.GetFileNameWithoutExtension(path), baseName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (sources.FirstOrDefault(path => ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) is { } raster)
        {
            return ImageSource.FromFile(raster);
        }

        Warn(sources.Any(path => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
            ? $"The image '{name}' is an SVG the build has not resized yet; build the project to see it."
            : $"The image '{name}' was not found in the project.");
        return Placeholder;
    }

    /// <summary>
    /// The build's copy of a <c>MauiImage</c>: Resizetizer writes PNGs to
    /// <c>obj/&lt;Configuration&gt;/&lt;TargetFramework&gt;[/&lt;RID&gt;]/resizetizer/r/</c>, as
    /// <c>name.png</c>, <c>name@2x.png</c> and <c>name@3x.png</c> (iOS, Mac Catalyst), <c>name.scale-200.png</c>
    /// (Windows) or <c>drawable-xhdpi/name.png</c> (Android). The newest build of this platform comes first.
    /// </summary>
    private string? FindResizedImage(string baseName)
    {
        string[] names =
        [
            $"{baseName}@2x.png", $"{baseName}.png", $"{baseName}@3x.png", $"{baseName}.scale-200.png", $"{baseName}.scale-100.png",
            Path.Combine("drawable-xhdpi", $"{baseName}.png"), Path.Combine("drawable", $"{baseName}.png")
        ];
        foreach (string folder in _resizedImageFolders)
        {
            if (names.Select(candidate => Path.Combine(folder, candidate)).FirstOrDefault(File.Exists) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private string[] FindResizedImageFolders()
    {
        string? obj = ProjectDirectory is { } directory ? Path.Combine(directory, "obj") : null;
        if (obj is null || !Directory.Exists(obj))
        {
            return [];
        }

        string platform = OperatingSystem.IsWindows() ? "-windows" : "-maccatalyst";
        try
        {
            return Directory.EnumerateDirectories(obj, "resizetizer", SearchOption.AllDirectories)
                .Select(folder => Path.Combine(folder, "r"))
                .Where(Directory.Exists)
                .OrderByDescending(folder => folder.Contains(platform, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(Directory.GetLastWriteTimeUtc)
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The project's files matching <paramref name="pattern"/>, outside its build output, shallowest first.</summary>
    private static IEnumerable<string> ProjectFiles(string directory, string pattern)
    {
        var folders = new Queue<string>([directory]);
        var options = new EnumerationOptions { IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        while (folders.TryDequeue(out string? folder))
        {
            foreach (string file in Directory.EnumerateFiles(folder, pattern, options).Order(StringComparer.Ordinal))
            {
                yield return file;
            }

            foreach (string child in Directory.EnumerateDirectories(folder, "*", options).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(child);
                if (!(folder == directory && name.Equals("bin", StringComparison.OrdinalIgnoreCase)) &&
                    !(folder == directory && name.Equals("obj", StringComparison.OrdinalIgnoreCase)) &&
                    !name.StartsWith('.'))
                {
                    folders.Enqueue(child);
                }
            }
        }
    }

    // A picture glyph: the image exists but cannot be shown, or is missing.
    private static ImageSource Placeholder => new FontImageSource { Glyph = "\U0001F5BC", Size = 48, Color = Color.FromArgb("#94A3B8") };
}
