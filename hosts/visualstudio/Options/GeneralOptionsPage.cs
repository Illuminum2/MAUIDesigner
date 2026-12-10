using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

using Microsoft.VisualStudio.Shell;

namespace MauiDesigner.VisualStudio
{
    /// <summary>Tools &gt; Options &gt; MAUI Designer &gt; General.</summary>
    [Guid("5d6f0c1e-7a43-4b8e-9c2f-3e1b8a9d4f60")]
    public sealed class GeneralOptionsPage : DialogPage
    {
        /// <summary>
        /// Off by default: Visual Studio checks MAUI XAML bindings itself, so the designer's
        /// findings would mostly repeat its own (docs/PROTOCOL.md section 8).
        /// </summary>
        [Category("Bindings")]
        [DisplayName("Show binding problems in the Error List")]
        [Description("Lists the bindings the designer cannot resolve against the ViewModel (unknown members, missing x:DataType, type mismatches) in the Error List while the document is open in the MAUI Designer.")]
        [DefaultValue(false)]
        public bool ShowBindingProblemsInErrorList { get; set; }

        /// <summary>Raised after the user applied changed options.</summary>
        internal event EventHandler? Applied;

        /// <inheritdoc />
        protected override void OnApply(PageApplyEventArgs e)
        {
            base.OnApply(e);
            if (e.ApplyBehavior == ApplyKind.Apply)
            {
                Applied?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
