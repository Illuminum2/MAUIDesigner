using System.Text;

#if WINDOWS
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

using WindowsDataPackageView =
    Windows.ApplicationModel.DataTransfer.DataPackageView;
#endif

namespace MAUIDesigner.Fresh.App.Controls;

public static class CanvasToolboxDropPayload
{
    public const string DataFormat = "MauiDesigner.ControlType";

#if WINDOWS
    public static bool CanRead(WindowsDataPackageView data) =>
        data.Contains(DataFormat);

    public static async Task<string?> ReadControlTypeAsync(
        WindowsDataPackageView data)
    {
        if (!data.Contains(DataFormat))
        {
            return null;
        }

        object value = await data.GetDataAsync(DataFormat);
        if (value is string text)
        {
            return Normalize(text);
        }

        if (value is not IRandomAccessStream stream)
        {
            return null;
        }

        if (stream.Size > int.MaxValue)
        {
            throw new InvalidDataException(
                "The Toolbox payload is too large.");
        }

        using IInputStream input = stream.GetInputStreamAt(0);
        using var reader = new DataReader(input);
        uint length = checked((uint)stream.Size);
        await reader.LoadAsync(length);
        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        return ParseUtf8(bytes);
    }
#endif

    public static string? ParseUtf8(byte[] value) =>
        Normalize(Encoding.UTF8.GetString(value));

    /// <summary>
    /// Reads a plain-text Toolbox payload, used where the host cannot place a custom
    /// data format on the drag pasteboard (macOS cross-process drags). Accepts either
    /// <c>MauiDesigner.ControlType:&lt;full type name&gt;</c> or the bare type name.
    /// </summary>
    public static string? ParseText(string? value)
    {
        string text = value?.Trim() ?? string.Empty;
        const string prefix = DataFormat + ":";
        return Normalize(text.StartsWith(prefix, StringComparison.Ordinal)
            ? text[prefix.Length..]
            : text);
    }

    private static string? Normalize(string? value)
    {
        string controlType = value?.Trim() ?? string.Empty;
        return controlType.Length == 0 ? null : controlType;
    }
}
