using MauiDesigner.Host.Manifests;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class NativeLibraryResolverTests
    {
        private const string Dylib = "/packages/contoso.native/2.0.0/runtimes/maccatalyst-arm64/native/libcontoso.dylib";
        private const string Dll = @"C:\packages\contoso.native\2.0.0\runtimes\win-x64\native\contoso.dll";
        private const string Framework = "/packages/contoso.native/2.0.0/runtimes/maccatalyst/native/Skia.framework/Skia";
        private const string Other = "/packages/other/1.0.0/runtimes/maccatalyst-arm64/native/libother.dylib";

        private static readonly string[] Libraries = { Other, Dylib, Framework };

        [Theory]
        [InlineData("contoso", Dylib)]
        [InlineData("libcontoso", Dylib)]
        [InlineData("libcontoso.dylib", Dylib)]
        [InlineData("LIBCONTOSO.DYLIB", Dylib)]
        [InlineData("@rpath/libcontoso.dylib", Dylib)]
        [InlineData("other", Other)]
        [InlineData("Skia", Framework)]
        [InlineData("Skia.framework/Skia", Framework)]
        [InlineData("@rpath/Skia.framework/Skia", Framework)]
        public void Names_resolve_with_the_runtimes_prefix_and_suffix_variations(string name, string expected)
        {
            Assert.Equal(expected, NativeLibraryResolver.Resolve(Libraries, name));
        }

        [Fact]
        public void The_name_as_written_wins_over_a_variation()
        {
            const string bare = "/packages/a/1.0.0/runtimes/maccatalyst-arm64/native/contoso";

            Assert.Equal(bare, NativeLibraryResolver.Resolve(new[] { Dylib, bare }, "contoso"));
            Assert.Equal(Dll, NativeLibraryResolver.Resolve(new[] { Dll }, "contoso.dll"));
            Assert.Equal(Dll, NativeLibraryResolver.Resolve(new[] { Dll }, "contoso"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("missing")]
        [InlineData("/usr/lib/libcontoso.dylib")]
        [InlineData("__Internal")]
        [InlineData("Other.framework/Skia")]
        public void Unknown_and_absolute_names_are_left_to_the_runtime(string? name)
        {
            Assert.Null(NativeLibraryResolver.Resolve(Libraries, name));
        }

        [Theory]
        [InlineData("runtimes/maccatalyst-arm64/native/libcontoso.dylib", true)]
        [InlineData("runtimes/linux-x64/native/libcontoso.so", true)]
        [InlineData("runtimes/win-x64/native/contoso.dll", true)]
        [InlineData("runtimes/maccatalyst/native/Skia.framework/Skia", true)]
        [InlineData("runtimes/maccatalyst/native/Skia.framework/Versions/A/Skia", true)]
        [InlineData("runtimes/maccatalyst/native/Skia.framework/Info.plist", false)]
        [InlineData("runtimes/maccatalyst/native/Skia.framework/Headers/skia.h", false)]
        [InlineData("runtimes/maccatalyst-arm64/native/libcontoso.a", false)]
        [InlineData("runtimes/maccatalyst-arm64/native/_._", false)]
        public void Only_shared_libraries_and_framework_binaries_are_loadable(string path, bool loadable)
        {
            Assert.Equal(loadable, NativeLibraryResolver.IsLoadable(path));
        }
    }
}
