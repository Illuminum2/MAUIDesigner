using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// What an IDE toolbox item carries when it is dragged onto the designer canvas: the
    /// control's full type name, in two formats. <see cref="DataFormat"/> holds it as UTF-8;
    /// the plain text formats hold <see cref="EncodeText"/>. Windows does not always hand a
    /// custom clipboard format of a cross-process OLE drag to WinUI (the designer sees it
    /// listed but cannot read it), while Unicode text always comes through, so a host puts
    /// both on the drag and the designer reads whichever works.
    /// </summary>
    public static class ToolboxDragPayload
    {
        /// <summary>The custom clipboard format, registered by name.</summary>
        public const string DataFormat = "MauiDesigner.ControlType";

        /// <summary>
        /// Starts the text form, so the designer can tell a toolbox item from other dragged text.
        /// </summary>
        public const string TextPrefix = DataFormat + ":";

        /// <summary>The text form: <c>MauiDesigner.ControlType:&lt;full type name&gt;</c>.</summary>
        public static string EncodeText(string controlType) =>
            TextPrefix + RequireControlType(controlType);

        /// <summary>The <see cref="DataFormat"/> form: the type name as UTF-8, without a BOM.</summary>
        public static byte[] EncodeUtf8(string controlType) =>
            new UTF8Encoding(false).GetBytes(RequireControlType(controlType));

        /// <summary>
        /// The type name in a text payload, or <c>null</c> when there is none. With
        /// <paramref name="requirePrefix"/> only <see cref="EncodeText"/>'s form counts, for
        /// formats that also carry ordinary dragged text; without, a bare type name does too.
        /// </summary>
        public static string? DecodeText(string? text, bool requirePrefix = false)
        {
            string value = text?.Trim() ?? string.Empty;
            if (value.StartsWith(TextPrefix, StringComparison.Ordinal))
            {
                return Normalize(value.Substring(TextPrefix.Length));
            }

            return requirePrefix ? null : Normalize(value);
        }

        /// <summary>The type name in a <see cref="DataFormat"/> payload, or <c>null</c>.</summary>
        public static string? DecodeUtf8(byte[]? bytes) =>
            bytes is null ? null : DecodeText(Encoding.UTF8.GetString(bytes).TrimStart('﻿').TrimEnd('\0'));

        /// <summary>
        /// The type name in a <see cref="DataFormat"/> stream, read from its start; the
        /// stream's position is restored.
        /// </summary>
        public static string? DecodeStream(Stream stream)
        {
            if (stream is null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            long originalPosition = stream.CanSeek ? stream.Position : 0;
            try
            {
                if (stream.CanSeek)
                {
                    stream.Position = 0;
                }

                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                return DecodeUtf8(copy.ToArray());
            }
            finally
            {
                if (stream.CanSeek)
                {
                    stream.Position = originalPosition;
                }
            }
        }

        /// <summary>
        /// The control type of a dropped item, from the first of <paramref name="readers"/>
        /// that finds one. A reader reads one format the drop offers and returns <c>null</c>
        /// when that format holds no toolbox item. A reader that throws, as one does for a
        /// format a cross-process drag lists but cannot render, does not stop the next:
        /// Windows reports that with whatever exception its HRESULT maps to, so any failure
        /// counts except cancellation. When no reader finds a control type this throws
        /// <see cref="InvalidDataException"/>, naming each failure (with its exception type and
        /// HRESULT) and <paramref name="offeredFormats"/>.
        /// </summary>
        public static async Task<string> ReadFirstAsync(
            IEnumerable<(string Format, Func<Task<string?>> ReadAsync)> readers,
            IEnumerable<string> offeredFormats)
        {
            var failures = new List<string>();
            foreach ((string format, Func<Task<string?>> readAsync) in readers)
            {
                try
                {
                    if (await readAsync() is string controlType)
                    {
                        return controlType;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failures.Add($"{format}: {exception.Message.Trim()} ({exception.GetType().Name} 0x{exception.HResult:X8})");
                }
            }

            string formats = string.Join(", ", offeredFormats);
            throw new InvalidDataException(failures.Count > 0
                ? $"The dropped item could not be read ({string.Join("; ", failures)}). Formats offered: {formats}."
                : $"The dropped item is not a Toolbox control. Formats offered: {formats}.");
        }

        private static string RequireControlType(string controlType) =>
            Normalize(controlType) ?? throw new ArgumentException("A control type is required.", nameof(controlType));

        private static string? Normalize(string? value)
        {
            string controlType = value?.Trim() ?? string.Empty;
            return controlType.Length == 0 ? null : controlType;
        }
    }
}
