namespace MauiDesigner.Core.Mvvm;

/// <summary>Where a project's compiled types are read from (docs/mvvm.md section 3).</summary>
/// <param name="AssemblyPaths">The project's assembly first, then those of the projects it references.</param>
/// <param name="ReferenceDirectories">Where references are looked up, after the assemblies' own folders.</param>
/// <param name="ProjectDirectories">The folders whose C# sources make up the assemblies, for staleness.</param>
public sealed record ProjectTypesSource(
    IReadOnlyList<string> AssemblyPaths,
    IReadOnlyList<string> ReferenceDirectories,
    IReadOnlyList<string> ProjectDirectories);

public enum ProjectTypesState
{
    /// <summary>The document belongs to no known project.</summary>
    NoProject,

    Loading,

    Ready,

    /// <summary>The project has no compiled assembly yet.</summary>
    NotBuilt,

    /// <summary>The assembly could not be read, e.g. while a build writes it.</summary>
    Failed
}

/// <param name="BuiltUtc">When the project's assembly was written.</param>
/// <param name="IsStale">Whether a C# source of the project is newer than its assembly.</param>
/// <param name="Message">Why loading failed.</param>
public sealed record ProjectTypesStatus(
    ProjectTypesState State,
    string? ProjectFile = null,
    DateTime? BuiltUtc = null,
    bool IsStale = false,
    string? Message = null)
{
    public static ProjectTypesStatus None { get; } = new(ProjectTypesState.NoProject);
}

/// <summary>
/// Keeps the open document's project types loaded: reads them off the calling thread, reloads
/// when a build writes the assemblies (debounced, since a build writes several files) and
/// tells when the sources are newer than the build. <see cref="ProjectTypes"/> is not thread
/// safe, so all work on it goes through <see cref="RunAsync{T}"/>, one call at a time.
/// Missing, locked or half-written assemblies never throw: the state says so instead.
/// </summary>
public sealed class ProjectTypesService : IDisposable
{
    private static readonly string[] IgnoredSourceFolders = ["bin", "obj", ".git", ".vs", ".idea", "node_modules"];
    private const int MaxRetries = 3;

    private readonly object _gate = new();
    // One load at a time (Load's task and reload timer callbacks can overlap), so the load that
    // starts last, which read the newest assembly, also publishes last.
    private readonly object _loadGate = new();
    private readonly SemaphoreSlim _access = new(1, 1);
    private readonly TimeSpan _debounce;
    private readonly List<FileSystemWatcher> _watchers = [];
    private ProjectTypes? _types;
    private ProjectTypesSource? _source;
    private Func<ProjectTypesSource?>? _locate;
    private string? _projectFile;
    private Timer? _reloadTimer;
    private Timer? _staleTimer;
    private int _generation;
    private int _request;
    private int _retries;
    private bool _disposed;

    public ProjectTypesService(TimeSpan? debounce = null)
    {
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
    }

    /// <summary>Raised on a background thread whenever <see cref="Status"/> or the loaded types change.</summary>
    public event EventHandler? Changed;

    public ProjectTypesStatus Status { get; private set; } = ProjectTypesStatus.None;

    /// <summary>Counts loads, so that results computed from older types can be told apart.</summary>
    public int Generation => Volatile.Read(ref _generation);

    /// <summary>
    /// Loads the types of <paramref name="projectFile"/>, located by <paramref name="locate"/>
    /// (which returns <c>null</c> while the project is not built), and watches the project.
    /// Calling it again replaces the project, or reloads it.
    /// </summary>
    public void Load(string? projectFile, Func<ProjectTypesSource?> locate)
    {
        ArgumentNullException.ThrowIfNull(locate);
        int request;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _locate = projectFile is null ? null : locate;
            _projectFile = projectFile;
            _retries = 0;
            request = ++_request;
            Watch(projectFile is null ? [] : [Path.GetDirectoryName(Path.GetFullPath(projectFile))!]);
        }

        if (projectFile is null)
        {
            Publish(request, null, ProjectTypesStatus.None);
            return;
        }

        SetStatus(new ProjectTypesStatus(ProjectTypesState.Loading, projectFile));
        Task.Run(() => LoadNow(projectFile, locate, request));
    }

    /// <summary>
    /// Runs <paramref name="work"/> on the loaded types off the calling thread; returns
    /// <c>default</c> when no types are loaded or <paramref name="work"/> fails on unreadable metadata.
    /// </summary>
    public async Task<T?> RunAsync<T>(Func<ProjectTypes, T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        await _access.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ProjectTypes? types = Volatile.Read(ref _types);
            if (types is null)
            {
                return default;
            }

            return await Task.Run(() => work(types), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException or InvalidOperationException)
        {
            return default;
        }
        finally
        {
            _access.Release();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _locate = null;
            Watch([]);
            _reloadTimer?.Dispose();
            _staleTimer?.Dispose();
        }
    }

    /// <summary>The newest write time of the C# sources under <paramref name="directories"/>, outside <c>bin/</c> and <c>obj/</c>.</summary>
    public static DateTime? NewestSourceWriteTimeUtc(IEnumerable<string> directories)
    {
        DateTime? newest = null;
        var pending = new Stack<string>(directories.Where(Directory.Exists));
        while (pending.TryPop(out string? directory))
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*.cs"))
                {
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    newest = newest is null || written > newest ? written : newest;
                }

                foreach (string child in Directory.EnumerateDirectories(directory))
                {
                    if (!IgnoredSourceFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                    {
                        pending.Push(child);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return newest;
    }

    /// <summary>Loads for the <see cref="Load"/> call numbered <paramref name="request"/>.</summary>
    private void LoadNow(string projectFile, Func<ProjectTypesSource?> locate, int request)
    {
        lock (_loadGate)
        {
            if (IsCurrent(request))
            {
                LoadLocked(projectFile, locate, request);
            }
        }
    }

    private bool IsCurrent(int request)
    {
        lock (_gate)
        {
            return !_disposed && request == _request;
        }
    }

    private void LoadLocked(string projectFile, Func<ProjectTypesSource?> locate, int request)
    {
        try
        {
            ProjectTypesSource? source = locate();
            if (source is null || source.AssemblyPaths.Count == 0)
            {
                Publish(request, null, new ProjectTypesStatus(ProjectTypesState.NotBuilt, projectFile));
                return;
            }

            ProjectTypes types = ProjectTypes.Load(source.AssemblyPaths, source.ReferenceDirectories);
            _ = types.ViewModels; // Reads the assemblies' types now rather than on the first lookup.
            DateTime built = File.GetLastWriteTimeUtc(source.AssemblyPaths[0]);
            lock (_gate)
            {
                if (_disposed || request != _request)
                {
                    return;
                }

                _retries = 0;
                Watch(source.ProjectDirectories.Prepend(Path.GetDirectoryName(Path.GetFullPath(projectFile))!));
            }

            Publish(request, (types, source), new ProjectTypesStatus(ProjectTypesState.Ready, projectFile, built, IsStale(source, built)));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or BadImageFormatException or
                InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            // A build may be writing the assembly: try again shortly.
            bool retry;
            lock (_gate)
            {
                retry = ++_retries <= MaxRetries;
            }

            Publish(request, null, new ProjectTypesStatus(ProjectTypesState.Failed, projectFile, Message: exception.Message));
            if (retry)
            {
                ScheduleReload(TimeSpan.FromTicks(_debounce.Ticks * 4));
            }
        }
        catch (Exception exception)
        {
            // Reloads run on timer threads, where any exception would end the designer.
            Publish(request, null, new ProjectTypesStatus(ProjectTypesState.Failed, projectFile, Message: exception.Message));
        }
    }

    private static bool IsStale(ProjectTypesSource source, DateTime built) =>
        NewestSourceWriteTimeUtc(source.ProjectDirectories) is { } newest && newest > built;

    /// <summary>Publishes a load result unless a newer <see cref="Load"/> started meanwhile.</summary>
    private void Publish(int request, (ProjectTypes Types, ProjectTypesSource Source)? loaded, ProjectTypesStatus status)
    {
        lock (_gate)
        {
            if (_disposed || request != _request)
            {
                return;
            }

            _generation++;
            Volatile.Write(ref _types, loaded?.Types);
            _source = loaded?.Source;
            Status = status;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetStatus(ProjectTypesStatus status)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            Status = status;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Watch(IEnumerable<string> directories)
    {
        foreach (FileSystemWatcher watcher in _watchers)
        {
            watcher.Dispose();
        }

        _watchers.Clear();
        foreach (string directory in directories.Where(Directory.Exists).Distinct())
        {
            try
            {
                var watcher = new FileSystemWatcher(directory)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Changed += OnFileChanged;
                watcher.Created += OnFileChanged;
                watcher.Renamed += OnFileChanged;
                watcher.Deleted += OnFileChanged;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException)
            {
                // Without a watcher the types only reload on the next Load.
            }
        }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        string name = Path.GetFileName(e.FullPath);
        if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && IsProjectAssembly(e.FullPath))
        {
            ScheduleReload(_debounce);
        }
        else if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !IsBuildOutput(e.FullPath))
        {
            ScheduleStaleCheck();
        }
    }

    private bool IsProjectAssembly(string path)
    {
        lock (_gate)
        {
            if (_source is null)
            {
                // Not built yet: the first build writes the assembly under obj/.
                return IsBuildOutput(path) && !path.Contains($"{Path.DirectorySeparatorChar}ref{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
            }

            string fileName = Path.GetFileName(path);
            return _source.AssemblyPaths.Any(assembly => string.Equals(Path.GetFileName(assembly), fileName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment is "obj" or "bin");

    private void ScheduleReload(TimeSpan delay)
    {
        lock (_gate)
        {
            if (_disposed || _locate is null)
            {
                return;
            }

            _reloadTimer ??= new Timer(_ => Reload());
            _reloadTimer.Change(delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Reload()
    {
        string? projectFile;
        Func<ProjectTypesSource?>? locate;
        int request;
        lock (_gate)
        {
            projectFile = _projectFile;
            locate = _locate;
            request = _request;
        }

        if (projectFile is not null && locate is not null)
        {
            LoadNow(projectFile, locate, request);
        }
    }

    private void ScheduleStaleCheck()
    {
        lock (_gate)
        {
            if (_disposed || _source is null)
            {
                return;
            }

            _staleTimer ??= new Timer(_ => CheckStale());
            _staleTimer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void CheckStale()
    {
        ProjectTypesSource? source;
        ProjectTypesStatus status;
        lock (_gate)
        {
            source = _source;
            status = Status;
        }

        if (source is null || status.State != ProjectTypesState.Ready || status.BuiltUtc is not { } built)
        {
            return;
        }

        bool stale = IsStale(source, built);
        if (stale != status.IsStale)
        {
            SetStatus(status with { IsStale = stale });
        }
    }
}
