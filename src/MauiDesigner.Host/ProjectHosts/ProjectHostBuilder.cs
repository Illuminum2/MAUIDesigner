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

        void StageRuntime(string buildRoot, DesignerInstallation designer, ProjectControlManifest manifest, string runtimeRoot);
    }

    /// <summary>
    /// Port of upstream <c>MauiDesigner.Vsix.ProjectDesignerHostBuilder</c>. Builds,
    /// once per (target, package set, designer build), a designer host that has the
    /// project's packages compiled in, and caches it under a content hash.
    /// </summary>
    public static class ProjectHostBuilder
    {
        private static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(30);

        public static ProjectHostResult Resolve(
            DesignerPlatform platform,
            string designerPath,
            ProjectControlManifest projectControls,
            string? cacheRoot = null,
            TextWriter? log = null)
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

            var key = ComputeKey(host.OverlayFormatVersion, designer.DesignerAssembly, projectControls);
            var hostRoot = Path.Combine(cacheRoot ?? host.DefaultCacheRoot, key);
            var runtimeRoot = Path.Combine(hostRoot, "runtime");
            var executablePath = host.ExecutablePath(runtimeRoot);
            var completionMarker = Path.Combine(runtimeRoot, ".complete");
            if (File.Exists(executablePath) && File.Exists(completionMarker))
            {
                return new ProjectHostResult(executablePath, true);
            }

            // Several IDE windows may ask for the same host at once; the lock file
            // replaces upstream's in-process SemaphoreSlim.
            using (AcquireLock(hostRoot + ".lock"))
            {
                if (!File.Exists(executablePath) || !File.Exists(completionMarker))
                {
                    var buildRoot = Path.Combine(hostRoot, "build");
                    host.PrepareProject(buildRoot, designer, projectControls);
                    RunBuild(buildRoot, host.BuildArguments(projectControls), log);
                    if (Directory.Exists(runtimeRoot))
                    {
                        Directory.Delete(runtimeRoot, true);
                    }

                    host.StageRuntime(buildRoot, designer, projectControls, runtimeRoot);
                    File.WriteAllText(
                        completionMarker,
                        DateTimeOffset.UtcNow.ToString("O"),
                        new UTF8Encoding(false));
                }
            }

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

        internal static string ComputeKey(
            string overlayFormatVersion,
            string designerAssembly,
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
            byte[] assemblyHash;
            using (var stream = File.OpenRead(designerAssembly))
            {
                assemblyHash = hash.ComputeHash(stream);
            }

            identity.Append('\n').Append(Convert.ToBase64String(assemblyHash));
            var key = hash.ComputeHash(Encoding.UTF8.GetBytes(identity.ToString()));
            return string.Concat(key.Take(16).Select(value => value.ToString("x2")));
        }

        private static FileStream AcquireLock(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var stopwatch = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (stopwatch.Elapsed < LockTimeout)
                {
                    Thread.Sleep(500);
                }
            }
        }

        private static void RunBuild(string buildRoot, string arguments, TextWriter? log)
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
                }
            };
            process.OutputDataReceived += collect;
            process.ErrorDataReceived += collect;
            log?.WriteLine($"dotnet {arguments}  (in {buildRoot})");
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
