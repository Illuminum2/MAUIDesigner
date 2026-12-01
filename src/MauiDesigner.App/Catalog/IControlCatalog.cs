using System.Collections.Immutable;
using System.Reflection;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Catalog;

public interface IControlCatalog
{
    event EventHandler? Changed;

    ImmutableArray<ControlDescriptor> Controls { get; }

    void RegisterAssembly(Assembly assembly);

    void RegisterFactory<TView>(Func<IServiceProvider, TView> factory)
        where TView : View;

    bool TryGet(ControlTypeId id, out ControlDescriptor? descriptor);

    View Create(ControlTypeId id);
}
