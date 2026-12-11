using System.IO;
using System.Runtime.InteropServices;

using MauiDesigner.Host.Protocol;

using Microsoft.VisualStudio.Shell;

using IComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using IOleDataObject = Microsoft.VisualStudio.OLE.Interop.IDataObject;
using WinFormsDataFormats = System.Windows.Forms.DataFormats;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// The data of a designer toolbox item (<see cref="ToolboxDragPayload"/>): the control
    /// type in the custom format, and as prefixed Unicode text, which WinUI can read from a
    /// cross-process OLE drag when it cannot read the custom format.
    /// </summary>
    internal static class DesignerToolboxPayload
    {
        public static OleDataObject Create(string controlType)
        {
            var data = new OleDataObject();
            data.SetData(
                ToolboxDragPayload.DataFormat,
                autoConvert: false,
                new MemoryStream(ToolboxDragPayload.EncodeUtf8(controlType), writable: false));
            data.SetData(
                WinFormsDataFormats.UnicodeText,
                autoConvert: true,
                ToolboxDragPayload.EncodeText(controlType));
            return data;
        }

        /// <summary>
        /// The control type of a toolbox item, from whichever of its formats can be read;
        /// <c>false</c> for items that are not the designer's.
        /// </summary>
        public static bool TryRead(IOleDataObject dataObject, out string? controlType) =>
            TryRead(new OleDataObject(dataObject), out controlType);

        /// <summary>
        /// <see cref="TryRead(IOleDataObject, out string?)"/> for a WPF drag's data, which
        /// implements the COM data object interface.
        /// </summary>
        public static bool TryRead(IComDataObject dataObject, out string? controlType) =>
            TryRead(new OleDataObject(dataObject), out controlType);

        private static bool TryRead(OleDataObject data, out string? controlType)
        {
            controlType = Read(data, ToolboxDragPayload.DataFormat, requirePrefix: false) ??
                          Read(data, WinFormsDataFormats.UnicodeText, requirePrefix: true);
            return controlType is not null;
        }

        private static string? Read(OleDataObject data, string format, bool requirePrefix)
        {
            try
            {
                if (!data.GetDataPresent(format, autoConvert: false))
                {
                    return null;
                }

                return data.GetData(format, autoConvert: false) switch
                {
                    string text => ToolboxDragPayload.DecodeText(text, requirePrefix),
                    Stream stream => ToolboxDragPayload.DecodeStream(stream),
                    _ => null
                };
            }
            catch (ExternalException)
            {
                // A format the data object lists but cannot render; the next one may work.
                return null;
            }
        }
    }
}
