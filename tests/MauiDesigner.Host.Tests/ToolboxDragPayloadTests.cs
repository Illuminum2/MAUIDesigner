using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>
    /// The toolbox item payload: Visual Studio encodes it (DesignerToolboxPayload), the
    /// designer decodes it from whichever drag format WinUI can read (CanvasToolboxDropPayload).
    /// </summary>
    public sealed class ToolboxDragPayloadTests
    {
        private const string Button = "Microsoft.Maui.Controls.Button";

        [Fact]
        public void The_text_form_round_trips_and_is_recognisable()
        {
            var text = ToolboxDragPayload.EncodeText(Button);

            Assert.Equal("MauiDesigner.ControlType:" + Button, text);
            Assert.Equal(Button, ToolboxDragPayload.DecodeText(text, requirePrefix: true));
        }

        [Fact]
        public void The_custom_format_round_trips_as_utf8_without_a_bom()
        {
            var bytes = ToolboxDragPayload.EncodeUtf8(Button);

            Assert.Equal(Encoding.UTF8.GetBytes(Button), bytes);
            Assert.Equal(Button, ToolboxDragPayload.DecodeUtf8(bytes));
        }

        [Fact]
        public void The_custom_format_tolerates_a_bom_and_the_terminating_null_of_an_hglobal()
        {
            var bytes = Encoding.UTF8.GetPreamble();
            Array.Resize(ref bytes, bytes.Length + Button.Length + 2);
            Encoding.UTF8.GetBytes(Button).CopyTo(bytes, 3);

            Assert.Equal(Button, ToolboxDragPayload.DecodeUtf8(bytes));
        }

        [Fact]
        public void A_stream_is_read_from_its_start_and_keeps_its_position()
        {
            using var stream = new MemoryStream(ToolboxDragPayload.EncodeUtf8(Button)) { Position = 5 };

            Assert.Equal(Button, ToolboxDragPayload.DecodeStream(stream));
            Assert.Equal(5, stream.Position);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("MauiDesigner.ControlType:  ")]
        public void Empty_payloads_have_no_control_type(string? text) =>
            Assert.Null(ToolboxDragPayload.DecodeText(text));

        [Fact]
        public void Ordinary_text_is_a_control_type_only_where_no_prefix_is_required()
        {
            Assert.Equal(Button, ToolboxDragPayload.DecodeText(" " + Button + "\n"));
            Assert.Null(ToolboxDragPayload.DecodeText(Button, requirePrefix: true));
            Assert.Null(ToolboxDragPayload.DecodeText("<Button />", requirePrefix: true));
        }

        [Fact]
        public void An_item_needs_a_control_type()
        {
            Assert.Throws<ArgumentException>(() => ToolboxDragPayload.EncodeText(" "));
            Assert.Throws<ArgumentException>(() => ToolboxDragPayload.EncodeUtf8(string.Empty));
        }

        [Fact]
        public async Task A_drop_is_read_from_the_first_format_that_holds_a_control_type()
        {
            var read = new List<string>();

            string controlType = await ToolboxDragPayload.ReadFirstAsync(
                new[]
                {
                    Reader("Text", () => { read.Add("Text"); return null; }),
                    Reader("Custom", () => { read.Add("Custom"); return Button; }),
                    Reader("Other", () => { read.Add("Other"); return "Microsoft.Maui.Controls.Label"; })
                },
                new[] { "Text", "Custom", "Other" });

            Assert.Equal(Button, controlType);
            Assert.Equal(new[] { "Text", "Custom" }, read);
        }

        // WinRT reports an unreadable format with whatever exception its HRESULT maps to,
        // not only COMException.
        [Theory]
        [InlineData(typeof(Exception))]
        [InlineData(typeof(COMException))]
        [InlineData(typeof(ArgumentException))]
        [InlineData(typeof(InvalidDataException))]
        public async Task A_format_that_cannot_be_read_falls_through_to_the_next(Type exceptionType)
        {
            string controlType = await ToolboxDragPayload.ReadFirstAsync(
                new[]
                {
                    Reader("Custom", () => throw (Exception)Activator.CreateInstance(exceptionType, "not rendered")!),
                    Reader("Text", () => Button)
                },
                new[] { "Custom", "Text" });

            Assert.Equal(Button, controlType);
        }

        [Fact]
        public async Task A_drop_nothing_can_be_read_from_names_each_failure_and_the_formats_offered()
        {
            var exception = await Assert.ThrowsAsync<InvalidDataException>(() => ToolboxDragPayload.ReadFirstAsync(
                new[]
                {
                    Reader("Text", () => null),
                    Reader("Custom", () => throw new COMException("Das angegebene Format ist nicht enthalten\r\n", unchecked((int)0x8004006A)))
                },
                new[] { "Text", "Custom" }));

            Assert.Equal(
                "The dropped item could not be read (Custom: Das angegebene Format ist nicht enthalten (COMException 0x8004006A)). Formats offered: Text, Custom.",
                exception.Message);
        }

        [Fact]
        public async Task Other_dragged_content_is_not_a_toolbox_control()
        {
            var exception = await Assert.ThrowsAsync<InvalidDataException>(() => ToolboxDragPayload.ReadFirstAsync(
                new[] { Reader("Text", () => null) },
                new[] { "Text" }));

            Assert.Equal("The dropped item is not a Toolbox control. Formats offered: Text.", exception.Message);
        }

        [Fact]
        public async Task Cancellation_is_not_a_read_failure()
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => ToolboxDragPayload.ReadFirstAsync(
                new[]
                {
                    Reader("Text", () => throw new OperationCanceledException()),
                    Reader("Custom", () => Button)
                },
                new[] { "Text", "Custom" }));
        }

        private static (string Format, Func<Task<string?>> ReadAsync) Reader(string format, Func<string?> read) =>
            (format, () => Task.FromResult(read()));
    }
}
