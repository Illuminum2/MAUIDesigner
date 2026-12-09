using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.Core.Tests.Mvvm;

/// <summary>
/// The compiled fixture app (<c>tests/Fakes/MauiDesigner.Fakes.ViewModels</c>, assembly
/// <c>Contoso.App</c>), which the test project references so that it and CommunityToolkit.Mvvm
/// are copied next to the tests.
/// </summary>
internal static class ContosoApp
{
    public const string ViewModels = "Contoso.App.ViewModels";
    public const string Models = "Contoso.App.Models";

    public static string AssemblyPath => Path.Combine(AppContext.BaseDirectory, "Contoso.App.dll");

    /// <summary>The running .NET's own assemblies stand in for the project's reference pack.</summary>
    public static string RuntimeDirectory => Path.GetDirectoryName(typeof(object).Assembly.Location)!;

    public static ProjectTypes Load() => ProjectTypes.Load([AssemblyPath], [RuntimeDirectory]);

    public static ClrTypeName ViewModel(string name) => new($"{ViewModels}.{name}");

    public static ClrTypeName Model(string name) => new($"{Models}.{name}");
}
