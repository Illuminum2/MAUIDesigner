namespace Microsoft.Maui.Graphics
{
    public class Color
    {
    }

}

namespace Microsoft.Maui.Hosting
{
    public sealed class MauiAppBuilder
    {
    }
}

namespace Microsoft.Maui.Controls
{
    public sealed class BindableProperty
    {
        public static BindableProperty Create(string name) => new BindableProperty();
    }

    public abstract class BindableObject : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

        public object? BindingContext { get; set; }
    }

    public abstract class Element : BindableObject
    {
    }

    public abstract class VisualElement : Element
    {
    }

    public abstract class View : VisualElement
    {
    }

    public abstract class Layout : View
    {
    }

    public abstract class Page : VisualElement
    {
    }

    public class ContentPage : Page
    {
    }

    [System.AttributeUsage(System.AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class XmlnsDefinitionAttribute : System.Attribute
    {
        public XmlnsDefinitionAttribute(string xmlNamespace, string clrNamespace)
        {
        }

        public string? AssemblyName { get; set; }
    }
}
