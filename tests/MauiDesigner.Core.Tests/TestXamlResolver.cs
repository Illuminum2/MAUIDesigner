using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

/// <summary>Resolves the handful of MAUI and toolkit controls the XAML tests use.</summary>
internal sealed class TestXamlResolver : IXamlTypeResolver
{
    public const string Maui = "http://schemas.microsoft.com/dotnet/2021/maui";
    public const string Toolkit = "http://schemas.microsoft.com/dotnet/2022/maui/toolkit";

    public static ControlTypeId Type(string name, string xamlNamespace = Maui) =>
        new(
            xamlNamespace == Toolkit ? "CommunityToolkit.Maui" : "Microsoft.Maui.Controls",
            $"{(xamlNamespace == Toolkit ? "CommunityToolkit.Maui.Views" : "Microsoft.Maui.Controls")}.{name}",
            xamlNamespace,
            name);

    public bool TryResolve(string xamlNamespace, string localName, out XamlTypeResolution? resolution)
    {
        bool container = localName is "Grid" or "VerticalStackLayout";
        bool known = container || localName is "ContentPage" or "ScrollView" or "Label" or
            "Button" or "Entry" or "Image" or "AvatarView" or "CollectionView";
        if (!known)
        {
            resolution = null;
            return false;
        }

        resolution = new XamlTypeResolution(
            Type(localName, xamlNamespace),
            localName != "ContentPage",
            localName switch
            {
                "ContentPage" or "ScrollView" => "Content",
                "Grid" or "VerticalStackLayout" => "Children",
                _ => null
            },
            default,
            container || localName == "ScrollView");
        return true;
    }
}
