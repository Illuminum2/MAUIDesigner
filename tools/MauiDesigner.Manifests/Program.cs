using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

using MauiDesigner.Core.Manifests;
using MauiDesigner.Core.Projects;
using MauiDesigner.Manifests.ProjectHosts;

namespace MauiDesigner.Manifests
{
    /// <summary>
    /// Command line contract: docs/PROTOCOL.md section 4.
    /// </summary>
    public static class Program
    {
        internal const string Usage =
            "Usage:\n" +
            "  MauiDesigner.Manifests [manifests] --project <csproj> --platform maccatalyst|windows\n" +
            "                         [--rid <runtime identifier>] [--out <file>]\n" +
            "  MauiDesigner.Manifests build-host --designer <designer .app, .exe or output dir>\n" +
            "                         --manifest <manifest json> --platform maccatalyst|windows\n" +
            "                         [--cache <directory>]\n";

        public static int Main(string[] args)
        {
            try
            {
                return Run(args, Console.Out);
            }
            catch (CommandLineException error)
            {
                Console.Error.WriteLine(error.Message);
                Console.Error.Write(Usage);
                return 2;
            }
            catch (Exception error) when (
                error is IOException or
                InvalidOperationException or
                UnauthorizedAccessException or
                JsonException or
                NotSupportedException)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        internal static int Run(string[] args, TextWriter output)
        {
            if (args.Length > 0 && (args[0] == "--help" || args[0] == "-h"))
            {
                output.Write(Usage);
                return 0;
            }

            // The manifests command is the default, so "--project ..." works without a verb.
            var hasVerb = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal);
            var command = hasVerb ? args[0] : "manifests";
            var options = Parse(args, hasVerb ? 1 : 0);

            switch (command)
            {
                case "manifests":
                    return RunManifests(options, output);
                case "build-host":
                    return RunBuildHost(options, output);
                default:
                    throw new CommandLineException($"Unknown command '{command}'.");
            }
        }

        private static int RunManifests(IReadOnlyDictionary<string, string> options, TextWriter output)
        {
            var project = Required(options, "--project");
            var platform = ParsePlatform(options);
            if (!File.Exists(project))
            {
                throw new CommandLineException($"Project file '{project}' does not exist.");
            }

            options.TryGetValue("--rid", out var runtimeIdentifier);
            var manifest = ProjectManifestBuilder.ForProject(
                Path.GetFullPath(project),
                platform,
                runtimeIdentifier);
            var json = ManifestJson.Serialize(manifest);
            if (options.TryGetValue("--out", out var outFile))
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(outFile));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(outFile, json, new UTF8Encoding(false));
            }
            else
            {
                output.WriteLine(json);
            }

            return 0;
        }

        private static int RunBuildHost(IReadOnlyDictionary<string, string> options, TextWriter output)
        {
            var designer = Required(options, "--designer");
            var manifestFile = Required(options, "--manifest");
            var platform = ParsePlatform(options);
            if (!File.Exists(manifestFile))
            {
                throw new CommandLineException($"Manifest file '{manifestFile}' does not exist.");
            }

            var manifest = JsonSerializer.Deserialize<ProjectControlManifest>(
                    File.ReadAllText(manifestFile),
                    ManifestJson.Options)
                ?? throw new InvalidOperationException($"Manifest file '{manifestFile}' is empty.");
            options.TryGetValue("--cache", out var cacheRoot);

            var result = ProjectHostBuilder.Resolve(
                platform,
                Path.GetFullPath(designer),
                manifest,
                cacheRoot is null ? null : Path.GetFullPath(cacheRoot),
                Console.Error);
            output.WriteLine(JsonSerializer.Serialize(
                new ProjectHostResultJson
                {
                    ExecutablePath = result.ExecutablePath,
                    UsesProjectPackages = result.UsesProjectPackages
                },
                ManifestJson.Options));
            return 0;
        }

        private static Dictionary<string, string> Parse(string[] args, int start)
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = start; index < args.Length; index++)
            {
                var name = args[index];
                if (!name.StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CommandLineException($"Unexpected argument '{name}'.");
                }

                if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CommandLineException($"Option '{name}' needs a value.");
                }

                options[name] = args[++index];
            }

            return options;
        }

        private static string Required(IReadOnlyDictionary<string, string> options, string name) =>
            options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value
                : throw new CommandLineException($"Missing required option '{name}'.");

        private static DesignerPlatform ParsePlatform(IReadOnlyDictionary<string, string> options)
        {
            var name = Required(options, "--platform");
            return DesignerPlatform.Parse(name)
                ?? throw new CommandLineException(
                    $"Unknown platform '{name}'. Use 'maccatalyst' or 'windows'.");
        }

        private sealed class ProjectHostResultJson
        {
            [System.Text.Json.Serialization.JsonPropertyName("executablePath")]
            public string ExecutablePath { get; set; } = string.Empty;

            [System.Text.Json.Serialization.JsonPropertyName("usesProjectPackages")]
            public bool UsesProjectPackages { get; set; }
        }
    }

    internal sealed class CommandLineException : Exception
    {
        public CommandLineException(string message)
            : base(message)
        {
        }
    }
}
