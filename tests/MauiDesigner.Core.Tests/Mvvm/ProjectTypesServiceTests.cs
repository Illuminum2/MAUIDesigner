using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.Core.Tests.Mvvm;

/// <summary>Loading, reloading and staleness of the project's types (docs/mvvm.md section 3).</summary>
public sealed class ProjectTypesServiceTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "maui-designer-types-" + Guid.NewGuid().ToString("N"));
    private readonly ProjectTypesService _service = new(TimeSpan.FromMilliseconds(50));

    public ProjectTypesServiceTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        _service.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task A_built_project_loads_off_the_calling_thread_and_runs_work_on_its_types()
    {
        (string project, ProjectTypesSource source) = BuiltProject();

        await LoadAsync(project, () => source, ProjectTypesState.Ready);

        Assert.Equal(project, _service.Status.ProjectFile);
        Assert.Equal(File.GetLastWriteTimeUtc(source.AssemblyPaths[0]), _service.Status.BuiltUtc);
        Assert.False(_service.Status.IsStale);
        Assert.Contains(
            ContosoApp.ViewModel("MainViewModel"),
            (await _service.RunAsync(types => types.ViewModels))!);
    }

    [Fact]
    public async Task An_unbuilt_project_and_no_project_have_no_types()
    {
        string project = Write("App/App.csproj", "<Project />");

        await LoadAsync(project, () => null, ProjectTypesState.NotBuilt);
        Assert.Null(await _service.RunAsync(types => types.ViewModels.Length as int?));

        _service.Load(null, () => throw new InvalidOperationException("not called"));
        Assert.Equal(ProjectTypesState.NoProject, _service.Status.State);
    }

    [Fact]
    public async Task An_assembly_that_cannot_be_read_fails_without_throwing()
    {
        string project = Write("App/App.csproj", "<Project />");
        string broken = Write("App/obj/Debug/net10.0/App.dll", "half written");

        await LoadAsync(project, () => new ProjectTypesSource([broken], [], []), ProjectTypesState.Failed);

        Assert.False(string.IsNullOrEmpty(_service.Status.Message));
        Assert.Null(await _service.RunAsync(types => types.ViewModels.Length as int?));
    }

    [Fact]
    public async Task An_unexpected_error_while_locating_fails_without_throwing()
    {
        string project = Write("App/App.csproj", "<Project />");

        await LoadAsync(project, () => throw new NotSupportedException("unexpected"), ProjectTypesState.Failed);

        Assert.Equal("unexpected", _service.Status.Message);
    }

    [Fact]
    public async Task A_slow_load_of_a_replaced_project_never_publishes()
    {
        (string project, ProjectTypesSource source) = BuiltProject();
        string other = Write("Other/Other.csproj", "<Project />");
        using var slowStarted = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var published = new List<string?>();
        _service.Changed += (_, _) =>
        {
            lock (published)
            {
                published.Add($"{_service.Status.State} {Path.GetFileName(_service.Status.ProjectFile)}");
            }
        };

        _service.Load(project, () =>
        {
            slowStarted.Set();
            release.Wait(Timeout);
            return source;
        });
        Assert.True(slowStarted.Wait(Timeout));
        // The other project's load waits for the slow one, which then must not publish.
        Task otherLoaded = WaitForAsync(() => _service.Status is { State: ProjectTypesState.NotBuilt } status && status.ProjectFile == other);
        _service.Load(other, () => null);
        release.Set();
        await otherLoaded.WaitAsync(Timeout);
        await Task.Delay(200);

        Assert.Equal(ProjectTypesState.NotBuilt, _service.Status.State);
        Assert.Equal(other, _service.Status.ProjectFile);
        lock (published)
        {
            Assert.DoesNotContain("Ready App.csproj", published);
        }
    }

    [Fact]
    public async Task A_build_that_rewrites_the_assembly_reloads_the_types()
    {
        (string project, ProjectTypesSource source) = BuiltProject();
        await LoadAsync(project, () => source, ProjectTypesState.Ready);
        int generation = _service.Generation;

        Task reloaded = WaitForAsync(() => _service.Generation > generation && _service.Status.State == ProjectTypesState.Ready);
        File.Copy(ContosoApp.AssemblyPath, source.AssemblyPaths[0], overwrite: true);
        File.SetLastWriteTimeUtc(source.AssemblyPaths[0], DateTime.UtcNow);

        await reloaded.WaitAsync(Timeout);
    }

    [Fact]
    public async Task A_source_newer_than_the_build_makes_the_types_stale()
    {
        (string project, ProjectTypesSource source) = BuiltProject();
        File.SetLastWriteTimeUtc(source.AssemblyPaths[0], DateTime.UtcNow.AddMinutes(-5));
        await LoadAsync(project, () => source, ProjectTypesState.Ready);
        Assert.False(_service.Status.IsStale);

        Task stale = WaitForAsync(() => _service.Status.IsStale);
        Write("App/ViewModels/MainViewModel.cs", "class Changed {}");

        await stale.WaitAsync(Timeout);
    }

    [Fact]
    public void Sources_in_bin_and_obj_do_not_count_as_newer_sources()
    {
        string source = Write("App/ViewModels/MainViewModel.cs", "class A {}");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-20));
        Write("App/obj/Debug/net10.0/App.g.cs", "class B {}");
        Write("App/bin/Generated.cs", "class C {}");

        Assert.Equal(
            File.GetLastWriteTimeUtc(source),
            ProjectTypesService.NewestSourceWriteTimeUtc([Path.Combine(_root, "App")]));
        Assert.Null(ProjectTypesService.NewestSourceWriteTimeUtc([Path.Combine(_root, "missing")]));
    }

    private (string Project, ProjectTypesSource Source) BuiltProject()
    {
        string project = Write("App/App.csproj", "<Project />");
        Write("App/ViewModels/MainViewModel.cs", "class A {}");
        File.SetLastWriteTimeUtc(Path.Combine(_root, "App", "ViewModels", "MainViewModel.cs"), DateTime.UtcNow.AddMinutes(-10));
        string assembly = Path.Combine(_root, "App", "obj", "Debug", "net10.0", "Contoso.App.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(assembly)!);
        File.Copy(ContosoApp.AssemblyPath, assembly);
        File.SetLastWriteTimeUtc(assembly, DateTime.UtcNow.AddMinutes(-1));
        return (project, new ProjectTypesSource(
            [assembly],
            [AppContext.BaseDirectory, ContosoApp.RuntimeDirectory],
            [Path.Combine(_root, "App")]));
    }

    private async Task LoadAsync(string project, Func<ProjectTypesSource?> locate, ProjectTypesState expected)
    {
        Task loaded = WaitForAsync(() => _service.Status.State == expected);
        _service.Load(project, locate);
        await loaded.WaitAsync(Timeout);
    }

    private Task WaitForAsync(Func<bool> condition)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.Changed += (_, _) =>
        {
            if (condition())
            {
                done.TrySetResult();
            }
        };
        return done.Task;
    }

    private string Write(string relativePath, string content)
    {
        string path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}
