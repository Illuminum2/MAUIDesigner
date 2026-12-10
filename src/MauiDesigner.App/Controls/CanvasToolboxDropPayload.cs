using MauiDesigner.Host.Protocol;

#if WINDOWS
using System.Runtime.InteropServices;

using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

using WindowsDataPackageView =
    Windows.ApplicationModel.DataTransfer.DataPackageView;
#endif

namespace MauiDesigner.App.Controls;

/// <summary>
/// Reads an IDE toolbox item dropped on the canvas (<see cref="ToolboxDragPayload"/>).
/// </summary>
public static class CanvasToolboxDropPayload
{
    public const string DataFormat = ToolboxDragPayload.DataFormat;

#if WINDOWS
    /// <summary>
    /// Whether the drag may be a toolbox item. Text is accepted too: Visual Studio's custom
    /// format is listed but often cannot be read from a cross-process OLE drag, while its
    /// prefixed Unicode text can. Whether the text is a toolbox item is known only on drop.
    /// </summary>
    public static bool CanRead(WindowsDataPackageView data) =>
        Contains(data, DataFormat) || Contains(data, StandardDataFormats.Text);

    /// <summary>
    /// The dropped control type: from the custom format if it can be read, else from the
    /// prefixed text. Throws <see cref="InvalidDataException"/> naming the formats on offer
    /// when neither holds a toolbox item.
    /// </summary>
    public static async Task<string?> ReadControlTypeAsync(
        WindowsDataPackageView data)
    {
        var failures = new List<string>();
        if (Contains(data, DataFormat))
        {
            try
            {
                if (await ReadDataAsync(await data.GetDataAsync(DataFormat)) is string controlType)
                {
                    return controlType;
                }
            }
            catch (COMException exception)
            {
                failures.Add($"{DataFormat}: {exception.Message.Trim()}");
            }
        }

        if (Contains(data, StandardDataFormats.Text))
        {
            try
            {
                if (ParseText(await data.GetTextAsync(), requirePrefix: true) is string controlType)
                {
                    return controlType;
                }
            }
            catch (COMException exception)
            {
                failures.Add($"{StandardDataFormats.Text}: {exception.Message.Trim()}");
            }
        }

        string formats = string.Join(", ", AvailableFormats(data));
        throw new InvalidDataException(failures.Count > 0
            ? $"The dropped item could not be read ({string.Join("; ", failures)}). Formats offered: {formats}."
            : $"The dropped item is not a Toolbox control. Formats offered: {formats}.");
    }

    private static async Task<string?> ReadStreamAsync(IRandomAccessStream stream)
    {
        if (stream.Size > 64 * 1024)
        {
            throw new InvalidDataException("The Toolbox payload is too large.");
        }

        using IInputStream input = stream.GetInputStreamAt(0);
        using var reader = new DataReader(input);
        uint length = checked((uint)stream.Size);
        await reader.LoadAsync(length);
        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        return ParseUtf8(bytes);
    }

    private static async Task<string?> ReadDataAsync(object value) =>
        value switch
        {
            string text => ParseText(text),
            IRandomAccessStream stream => await ReadStreamAsync(stream),
            byte[] bytes => ParseUtf8(bytes),
            _ => null
        };

    // Contains and AvailableFormats can fail for a source that went away mid-drag.
    private static bool Contains(WindowsDataPackageView data, string format)
    {
        try
        {
            return data.Contains(format);
        }
        catch (COMException)
        {
            return false;
        }
    }

    private static IEnumerable<string> AvailableFormats(WindowsDataPackageView data)
    {
        try
        {
            return data.AvailableFormats.ToList();
        }
        catch (COMException)
        {
            return ["(unknown)"];
        }
    }
#endif

    public static string? ParseUtf8(byte[] value) => ToolboxDragPayload.DecodeUtf8(value);

    /// <summary>
    /// Reads a plain-text Toolbox payload: <c>MauiDesigner.ControlType:&lt;full type name&gt;</c>,
    /// or, unless <paramref name="requirePrefix"/>, the bare type name. macOS hosts use text
    /// because they cannot put a custom data format on a cross-process drag; on Windows it is
    /// the fallback for the custom format, and must carry the prefix there, since any dragged
    /// text arrives in the same format.
    /// </summary>
    public static string? ParseText(string? value, bool requirePrefix = false) =>
        ToolboxDragPayload.DecodeText(value, requirePrefix);
}
