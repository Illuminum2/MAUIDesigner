using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>
    /// Round-trips the golden messages in docs/protocol-fixtures, which the Rider plugin's
    /// Kotlin protocol is tested against as well, so the two implementations cannot drift.
    /// </summary>
    public sealed class ProtocolFixtureTests
    {
        private static readonly string FixtureDirectory =
            Path.Combine(AppContext.BaseDirectory, "protocol-fixtures");

        public static IEnumerable<object[]> Messages() =>
            Directory.EnumerateFiles(FixtureDirectory, "*.jsonl")
                .OrderBy(file => file, StringComparer.Ordinal)
                .SelectMany(file => File.ReadAllLines(file)
                    .Select((line, index) => (line, location: $"{Path.GetFileName(file)}:{index + 1}")))
                .Where(entry => entry.line.Trim().Length > 0)
                .Select(entry => new object[] { entry.location, entry.line });

        [Theory]
        [MemberData(nameof(Messages))]
        public void Every_fixture_survives_a_parse_and_serialize_round_trip(string location, string line)
        {
            var message = DesignerProtocol.Parse(line);

            Assert.True(message is not null, $"{location} did not parse.");
            var written = DesignerProtocol.Serialize(message!);
            Assert.True(
                JsonNode.DeepEquals(JsonNode.Parse(line), JsonNode.Parse(written)),
                $"{location} changed in the round trip:\n  fixture: {line}\n  written: {written}");
        }

        [Fact]
        public void The_fixtures_use_every_message_type()
        {
            var declared = typeof(MessageTypes)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral)
                .Select(field => (string)field.GetRawConstantValue()!)
                .OrderBy(type => type, StringComparer.Ordinal);
            var used = Messages()
                .Select(entry => DesignerProtocol.Parse((string)entry[1])!.Type)
                .Distinct()
                .OrderBy(type => type, StringComparer.Ordinal);

            Assert.Equal(declared, used);
        }
    }
}
