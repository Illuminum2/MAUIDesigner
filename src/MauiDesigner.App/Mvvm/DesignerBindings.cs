using System.Collections.Immutable;
using MauiDesigner.App.Hosting;
using MauiDesigner.App.Xaml;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;
using MauiDesigner.Host.Projects;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App.Mvvm;

/// <summary>
/// The bindings of the open page against its project's compiled ViewModels (docs/mvvm.md):
/// finds the project (<c>project.info</c> from the host, <c>--designer-project</c>, else the
/// nearest <c>.csproj</c> above the document), keeps its types loaded and analyses the XAML
/// text whenever it changes. Metadata is read and analysed off the UI thread; <see cref="Changed"/>
/// is raised on it.
/// </summary>
public sealed class DesignerBindings : IDisposable
{
    private static readonly TimeSpan AnalysisDelay = TimeSpan.FromMilliseconds(150);

    private readonly ProjectTypesService _types = new();
    private readonly XamlWorkspace _xaml;
    private readonly CatalogBindingTargetTypes _targetTypes;
    private readonly IHostedDesignerBridge _bridge;
    private readonly DesignerPlatform _platform = OperatingSystem.IsWindows() ? DesignerPlatform.Windows : DesignerPlatform.MacCatalyst;
    private readonly object _gate = new();
    private CancellationTokenSource? _pendingAnalysis;
    private BindingSnapshot? _snapshot;
    private (BindingSnapshot Snapshot, DesignerDocument Document, IReadOnlyDictionary<ElementId, ImmutableArray<BindingDiagnostic>> Problems)? _problems;
    private bool _started;
    private BuildRequest _build = BuildRequest.None;

    public DesignerBindings(XamlWorkspace xaml, CatalogBindingTargetTypes targetTypes, IHostedDesignerBridge bridge)
    {
        _xaml = xaml;
        _targetTypes = targetTypes;
        _bridge = bridge;
        _xaml.TextChanged += (_, _) => ScheduleAnalysis();
        _types.Changed += (_, _) =>
        {
            RaiseChanged();
            ScheduleAnalysis();
        };
        _bridge.HostReady += (_, _) => RaiseChanged();
        _bridge.ProjectBuilt += (_, result) => MainThread.BeginInvokeOnMainThread(() => OnProjectBuilt(result));
    }

    /// <summary>Raised on the UI thread when <see cref="Status"/> or <see cref="Snapshot"/> changes.</summary>
    public event EventHandler? Changed;

    public ProjectTypesStatus Status => _types.Status;

    /// <summary>The analysis of the current XAML text, or <c>null</c> while it is being analysed or there are no types.</summary>
    public BindingSnapshot? Snapshot
    {
        get
        {
            BindingSnapshot? snapshot = Volatile.Read(ref _snapshot);
            return snapshot is not null &&
                snapshot.Generation == _types.Generation &&
                string.Equals(snapshot.Xaml, _xaml.Text, StringComparison.Ordinal)
                ? snapshot
                : null;
        }
    }

    /// <summary>Whether the host builds the project on request ("Build to refresh"). Standalone there is no build.</summary>
    public bool CanRequestBuild => _bridge.HostFeatures.Contains(HostFeatures.RequestBuild) && Status.ProjectFile is not null;

    /// <summary>Whether the host can show ViewModel members in the source ("Go to").</summary>
    public bool CanRevealSymbols => _bridge.HostFeatures.Contains(HostFeatures.RevealSymbol);

    /// <summary>The state of the last build the designer asked the host for.</summary>
    public BuildRequest Build => _build;

    /// <summary>Asks the host to build the project; the watcher reloads the rebuilt assembly. Call on the UI thread.</summary>
    public void RequestBuild()
    {
        if (!CanRequestBuild || _build.IsRunning)
        {
            return;
        }

        _build = new BuildRequest(BuildRequestState.Running, null);
        _bridge.SendRequestBuild(Status.ProjectFile!);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Asks the host to show <paramref name="type"/>, or its member <paramref name="memberName"/>, in
    /// the source: the type that declares the member, and for a CommunityToolkit-generated member
    /// the field, property or method it is generated from.
    /// </summary>
    public async Task RevealAsync(ClrTypeName type, string? memberName = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        ViewModelSymbol symbol = await RunAsync(types => types.SymbolOf(type, memberName)).ConfigureAwait(false) ??
            new ViewModelSymbol(type.FullName, null, memberName, null);
        _bridge.SendRevealSymbol(Status.ProjectFile, ProtocolSymbol(symbol));
    }

    /// <summary>The protocol form of a symbol (docs/PROTOCOL.md section 8).</summary>
    public static DesignerSymbol ProtocolSymbol(ViewModelSymbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return new DesignerSymbol
        {
            TypeName = symbol.TypeName,
            AssemblyName = symbol.AssemblyName,
            MemberName = symbol.MemberName,
            SourceMemberName = symbol.Source?.Name,
            SourceMemberKind = symbol.Source?.Kind switch
            {
                GeneratorSourceKind.Field => SymbolKinds.Field,
                GeneratorSourceKind.Property => SymbolKinds.Property,
                GeneratorSourceKind.Method => SymbolKinds.Method,
                _ => null
            }
        };
    }

    /// <summary>The protocol form of binding problems (<c>designer.diagnostics</c>).</summary>
    public static List<DesignerBindingDiagnostic> ProtocolDiagnostics(IEnumerable<BindingDiagnostic> diagnostics) =>
        diagnostics
            .Select(diagnostic => new DesignerBindingDiagnostic
            {
                Code = diagnostic.Code.ToString(),
                Severity = diagnostic.Severity.ToString().ToLowerInvariant(),
                Message = diagnostic.Message,
                SourceRange = new DesignerSourceRange { Start = diagnostic.Range.Start, End = diagnostic.Range.End }
            })
            .ToList();

    /// <summary>Finds the document's project from the command line and starts loading its types.</summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        string? project = _bridge.ProjectPath ??
            (_bridge.DocumentPath is { } document ? ProjectAssemblyLocator.FindProjectFile(document) : null);
        Load(project, null);
    }

    /// <summary>Uses the project of a file opened without a host (docs/designer.md, "Standalone mode").</summary>
    public void UseProjectFile(string? projectFile)
    {
        _started = true;
        Load(projectFile, null);
    }

    /// <summary>Uses the project the host named; reloads it when the host reports a new build.</summary>
    public void UseHostProject(DesignerProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _started = true;
        Load(project.ProjectFile, project);
    }

    /// <summary>
    /// The binding problems of each element of <paramref name="document"/>: a problem inside an
    /// element's item template belongs to the element; one of the page itself to the root.
    /// While an edit is being analysed, the last result stands in, so glyphs do not flicker.
    /// </summary>
    public IReadOnlyDictionary<ElementId, ImmutableArray<BindingDiagnostic>> Problems(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        BindingSnapshot? snapshot = Snapshot;
        if (snapshot is null)
        {
            return Status.State == ProjectTypesState.Ready && _problems is { } last
                ? last.Problems
                : ImmutableDictionary<ElementId, ImmutableArray<BindingDiagnostic>>.Empty;
        }

        if (_problems is { } cached && ReferenceEquals(cached.Snapshot, snapshot) && ReferenceEquals(cached.Document, document))
        {
            return cached.Problems;
        }

        XamlSourceMap? map = _xaml.SourceMap(document);
        IReadOnlyDictionary<ElementId, ImmutableArray<BindingDiagnostic>> problems = snapshot.Analysis.Diagnostics
            .GroupBy(diagnostic => map?.FindElementAt(diagnostic.ElementRange.Start) ?? document.Root.Id)
            .ToImmutableDictionary(group => group.Key, group => group.ToImmutableArray());
        _problems = (snapshot, document, problems);
        return problems;
    }

    /// <summary>Runs <paramref name="work"/> on the project's types off the UI thread; <c>default</c> when there are none.</summary>
    public Task<T?> RunAsync<T>(Func<ProjectTypes, T> work) => _types.RunAsync(work);

    public void Dispose()
    {
        _pendingAnalysis?.Cancel();
        _types.Dispose();
    }

    private void Load(string? projectFile, DesignerProjectInfo? host)
    {
        DesignerPlatform platform = _platform;
        _types.Load(projectFile, () =>
        {
            ProjectAssemblies? located = ProjectAssemblyLocator.Locate(
                projectFile!,
                platform,
                host?.AssemblyPath,
                host?.TargetFramework,
                host?.ReferencePaths);
            return located is null
                ? null
                : new ProjectTypesSource(located.AssemblyPaths, located.ReferenceDirectories, located.ProjectDirectories);
        });
    }

    private void ScheduleAnalysis()
    {
        CancellationTokenSource pending = new();
        lock (_gate)
        {
            _pendingAnalysis?.Cancel();
            _pendingAnalysis = pending;
        }

        _ = AnalyzeAsync(pending.Token);
    }

    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(AnalysisDelay, cancellationToken).ConfigureAwait(false);
            string? xaml = _xaml.Text;
            int generation = _types.Generation;
            if (xaml is null)
            {
                return;
            }

            BindingSnapshot? snapshot = await _types.RunAsync(
                types =>
                {
                    try
                    {
                        return BindingSnapshot.Create(types, xaml, generation, _targetTypes);
                    }
                    catch (System.Xml.XmlException)
                    {
                        return null;
                    }
                },
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Volatile.Write(ref _snapshot, snapshot);
            if (snapshot is not null)
            {
                _bridge.SendDiagnostics(ProtocolDiagnostics(snapshot.Analysis.Diagnostics));
            }

            RaiseChanged();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnProjectBuilt(HostedBuildResult result)
    {
        if (!_build.IsRunning)
        {
            return;
        }

        _build = result.Succeeded
            ? BuildRequest.None
            : new BuildRequest(BuildRequestState.Failed, result.Message ?? "The build failed.");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseChanged() => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke(this, EventArgs.Empty));
}

public enum BuildRequestState
{
    None,
    Running,
    Failed
}

/// <summary>A build the designer asked the host for ("Build to refresh").</summary>
public sealed record BuildRequest(BuildRequestState State, string? Message)
{
    public static BuildRequest None { get; } = new(BuildRequestState.None, null);

    public bool IsRunning => State == BuildRequestState.Running;
}
