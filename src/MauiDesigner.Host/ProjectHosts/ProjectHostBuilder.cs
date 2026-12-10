using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Projects;

namespace MauiDesigner.Host.ProjectHosts
{
    public sealed class ProjectHostResult
    {
        public ProjectHostResult(string executablePath, bool usesProjectPackages)
        {
            ExecutablePath = executablePath;
            UsesProjectPackages = usesProjectPackages;
        }

        public string ExecutablePath { get; }

        public bool UsesProjectPackages { get; }
    }

    /// <summary>The built native designer the overlay is derived from.</summary>
    internal sealed class DesignerInstallation
    {
        public DesignerInstallation(string executablePath, string assemblyDirectory, string? bundlePath = null)
        {
            ExecutablePath = executablePath;
            AssemblyDirectory = assemblyDirectory;
            BundlePath = bundlePath;
        }

        /// <summary>The executable to start when no project packages are needed.</summary>
        public string ExecutablePath { get; }

        /// <summary>Directory holding <c>MauiDesigner.dll</c> and <c>MauiDesigner.Core.dll</c>.</summary>
        public string AssemblyDirectory { get; }

        /// <summary>The <c>.app</c> bundle on macOS; <c>null</c> on Windows.</summary>
        public string? BundlePath { get; }

        public string DesignerAssembly => Path.Combine(AssemblyDirectory, "MauiDesigner.dll");

        public string CoreAssembly => Path.Combine(AssemblyDirectory, "MauiDesigner.Core.dll");
    }

    /// <summary>
    /// A platform specific way to build a designer host that references the
    /// project's packages ("overlay"), see <see cref="ProjectHostBuilder"/>.
    /// </summary>
    internal interface IProjectHostPlatform
    {
        /// <summary>Part of the cache key; bump it when the generated overlay changes.</summary>
        string OverlayFormatVersion { get; }

        string DefaultCacheRoot { get; }

        DesignerInstallation Locate(string designerPath);

        /// <summary>Throws when the overlay cannot be built on this machine.</summary>
        void EnsureCanBuild();

        string ExecutablePath(string runtimeRoot);

        void PrepareProject(string buildRoot, DesignerInstallation designer, ProjectControlManifest manifest);

        string BuildArguments(ProjectControlManifest manifest);

        void StageRuntime(
            string buildRoot,
            DesignerInstallation designer,
            ProjectControlManifest manifest,
            string runtimeRoot,
            IProgress<ProjectHostProgress>? progress);
    }

    /// <summary>
    /// Builds, once per (target, package set, designer build), a designer host that has the
    /// project's packages compiled in, and caches it under a content hash.
    /// </summary>
    public static class ProjectHostBuilder
    {
        private static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(30);

        /// <summary>
        /// The designer host for the project's packages: the designer itself when there are
        /// none, else the cached project host, built first if needed. <c>progress</c> receives
        /// the steps of that build, on any thread, so an IDE can show them; nothing is reported
        /// for a cache hit.
        /// </summary>
        public static ProjectHostResult Resolve(
            DesignerPlatform platform,
            string designerPath,
            ProjectControlManifest projectControls,
            string? cacheRoot = null,
            TextWriter? log = null,
            IProgress<ProjectHostProgress>? progress = null)
        {
            var host = ForPlatform(platform);
            var designer = host.Locate(designerPath);
            if (projectControls.Packages.Count == 0)
            {
                return new ProjectHostResult(designer.ExecutablePath, false);
            }

            host.EnsureCanBuild();
            if (!File.Exists(designer.DesignerAssembly) || !File.Exists(designer.CoreAssembly))
            {
                throw new InvalidOperationException(
                    "The native designer runtime assemblies are incomplete: expected MauiDesigner.dll and " +
                    $"MauiDesigner.Core.dll in '{designer.AssemblyDirectory}'.");
            }

            var key = ComputeKey(host.OverlayFormatVersion, DesignerAssemblies(designer), projectControls);
            var root = cacheRoot ?? host.DefaultCacheRoot;
            var hostRoot = Path.Combine(root, key);
            var runtimeRoot = Path.Combine(hostRoot, "runtime");
            var executablePath = host.ExecutablePath(runtimeRoot);
            var completionMarker = Path.Combine(runtimeRoot, ".complete");
            if (File.Exists(executablePath) && File.Exists(completionMarker))
            {
                MarkUsed(completionMarker);
                PruneCache(root, key, DateTime.UtcNow);
                return new ProjectHostResult(executablePath, true);
            }

            // Several IDE windows, or IDEs, may ask for the same host at once.
            using (AcquireLock(
                       hostRoot + ".lock",
                       () => progress?.Report(new ProjectHostProgress(
                           "Waiting for another window that is preparing the same designer host..."))))
            {
                if (!File.Exists(executablePath) || !File.Exists(completionMarker))
                {
                    var buildRoot = Path.Combine(hostRoot, "build");
                    progress?.Report(new ProjectHostProgress("Writing the designer host project..."));
                    host.PrepareProject(buildRoot, designer, projectControls);
                    RunBuild(buildRoot, host.BuildArguments(projectControls), log, progress);
                    if (Directory.Exists(runtimeRoot))
                    {
                        Directory.Delete(runtimeRoot, true);
                    }

                    host.StageRuntime(buildRoot, designer, projectControls, runtimeRoot, progress);
                    File.WriteAllText(
                        completionMarker,
                        DateTimeOffset.UtcNow.ToString("O"),
                        new UTF8Encoding(false));

                    // The runtime is a copy; the build (about three times its size) is not used again.
                    TryDeleteDirectory(buildRoot);
                }
            }

            PruneCache(root, key, DateTime.UtcNow);

            if (!File.Exists(executablePath))
            {
                throw new InvalidOperationException(
                    "The project-specific MAUI Designer host build completed " +
                    "without producing an executable.");
            }

            return new ProjectHostResult(executablePath, true);
        }

        internal static IProjectHostPlatform ForPlatform(DesignerPlatform platform) =>
            platform == DesignerPlatform.Windows
                ? new WindowsProjectHost()
                : new MacCatalystProjectHost();

        /// <summary>
        /// The designer's own assemblies, whose contents make up the designer build in the cache
        /// key: a change in any of them (not only <c>MauiDesigner.dll</c>) needs a new host.
        /// </summary>
        private static IEnumerable<string> DesignerAssemblies(DesignerInstallation designer) =>
            new[] { designer.DesignerAssembly, designer.CoreAssembly }
                .Concat(Directory.EnumerateFiles(designer.AssemblyDirectory, "MauiDesigner.*.dll")
                    .Where(path => !string.Equals(path, designer.CoreAssembly, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.Ordinal));

        internal static string ComputeKey(
            string overlayFormatVersion,
            IEnumerable<string> designerAssemblies,
            ProjectControlManifest projectControls)
        {
            var identity = new StringBuilder(overlayFormatVersion)
                .Append('\n')
                .Append(projectControls.Target);
            foreach (var package in projectControls.Packages
                         .OrderBy(package => package.Id, StringComparer.OrdinalIgnoreCase))
            {
                identity.Append('\n')
                    .Append(package.Id)
                    .Append('/')
                    .Append(package.Version);
            }

            using var hash = SHA256.Create();
            foreach (var assembly in designerAssemblies)
            {
                using var stream = File.OpenRead(assembly);
                identity.Append('\n').Append(Convert.ToBase64String(hash.ComputeHash(stream)));
            }

            var key = hash.ComputeHash(Encoding.UTF8.GetBytes(identity.ToString()));
            return string.Concat(key.Take(16).Select(value => value.ToString("x2")));
        }

        /// <summary>How long a host may go without being started before the cache removes it.</summary>
        internal static readonly TimeSpan UnusedHostLifetime = TimeSpan.FromDays(14);

        /// <summary>
        /// Removes the hosts in <paramref name="cacheRoot"/>, other than <paramref name="keep"/>, that
        /// were not started for <see cref="UnusedHostLifetime"/>: every designer update and every
        /// change to a project's packages makes a new host, of a few hundred MB, and the old ones
        /// are never started again. Hosts another process is building are left alone.
        /// </summary>
        internal static void PruneCache(string cacheRoot, string keep, DateTime nowUtc)
        {
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateDirectories(cacheRoot).ToList();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return;
            }

            foreach (var entry in entries)
            {
                if (string.Equals(Path.GetFileName(entry), keep, StringComparison.OrdinalIgnoreCase) ||
                    nowUtc - LastUsed(entry) < UnusedHostLifetime)
                {
                    continue;
                }

                FileStream lockStream;
                try
                {
                    // Deleted on close, so no lock file is left behind either.
                    lockStream = new FileStream(
                        entry + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    continue;
                }

                using (lockStream)
                {
                    TryDeleteDirectory(entry);
                }
            }
        }

        /// <summary>When the host in <paramref name="entry"/> was last started, or built.</summary>
        private static DateTime LastUsed(string entry)
        {
            var marker = Path.Combine(entry, "runtime", ".complete");
            return File.Exists(marker) ? File.GetLastWriteTimeUtc(marker) : Directory.GetLastWriteTimeUtc(entry);
        }

        private static void MarkUsed(string completionMarker)
        {
            try
            {
                File.SetLastWriteTimeUtc(completionMarker, DateTime.UtcNow);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
            }
        }

        private static FileStream AcquireLock(string path, Action onWait)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var stopwatch = Stopwatch.StartNew();
            var waiting = false;
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (stopwatch.Elapsed < LockTimeout)
                {
                    if (!waiting)
                    {
                        waiting = true;
                        onWait();
                    }

                    Thread.Sleep(500);
                }
            }
        }

        /// <summary>
        /// The step a line of <c>dotnet build</c> output starts, or <c>null</c>: the build first
        /// restores the project's packages, then compiles.
        /// </summary>
        internal static string? BuildStep(string line)
        {
            if (line.IndexOf("Determining projects to restore", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return RestoreStep;
            }

            return line.TrimStart().StartsWith("Restored ", StringComparison.OrdinalIgnoreCase) ||
                   line.IndexOf("up-to-date for restore", StringComparison.OrdinalIgnoreCase) >= 0
                ? "Building the designer host with the project's controls..."
                : null;
        }

        private const string RestoreStep = "Restoring the project's NuGet packages...";

        private static void RunBuild(
            string buildRoot,
            string arguments,
            TextWriter? log,
            IProgress<ProjectHostProgress>? progress)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = DotnetExecutable(),
                Arguments = arguments,
                WorkingDirectory = buildRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            // When this tool itself runs inside an MSBuild/test process, these would
            // point the child build at the wrong SDK.
            foreach (var variable in new[]
                     {
                         "MSBuildExtensionsPath", "MSBUILD_EXE_PATH", "MSBuildSDKsPath",
                         "MSBuildLoadMicrosoftTargetsReadOnly", "DOTNET_HOST_PATH"
                     })
            {
                startInfo.Environment.Remove(variable);
            }

            var lines = new List<string>();
            using var process = new Process { StartInfo = startInfo };
            DataReceivedEventHandler collect = (_, line) =>
            {
                if (line.Data is null)
                {
                    return;
                }

                lock (lines)
                {
                    lines.Add(line.Data);
                    log?.WriteLine(line.Data);
                    if (BuildStep(line.Data) is string step)
                    {
                        progress?.Report(new ProjectHostProgress(step));
                    }
                }
            };
            process.OutputDataReceived += collect;
            process.ErrorDataReceived += collect;
            log?.WriteLine($"dotnet {arguments}  (in {buildRoot})");
            progress?.Report(new ProjectHostProgress(RestoreStep));
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "The project-specific MAUI Designer host could not be built. " +
                    LastBuildMessage(lines));
            }
        }

        /// <summary>
        /// The <c>dotnet</c> running this process (the CLI), else <c>dotnet</c> from PATH
        /// (for example inside Visual Studio).
        /// </summary>
        private static string DotnetExecutable()
        {
            string? current;
            using (var process = Process.GetCurrentProcess())
            {
                current = process.MainModule?.FileName;
            }

            var name = current is null ? null : Path.GetFileNameWithoutExtension(current);
            return string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase)
                ? current!
                : "dotnet";
        }

        private static string LastBuildMessage(IReadOnlyList<string> output)
        {
            var errors = output
                .Where(line => line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            return errors.Length > 0
                ? errors[errors.Length - 1].Trim()
                : "Run dotnet workload restore for the project and try again.";
        }
    }
}
