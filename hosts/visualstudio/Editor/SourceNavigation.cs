using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Threading;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// Links the designer's selection and the XAML text views of the same buffer
    /// (docs/PROTOCOL.md section 6): user caret moves are reported (debounced), and a
    /// revealed element gets the caret and is scrolled into view without taking focus.
    /// </summary>
    internal sealed class SourceNavigation : IVsTextManagerEvents2, IDisposable
    {
        private const int CaretDebounceMilliseconds = 150;

        private readonly IVsTextLines _textLines;
        private readonly ITextBuffer _dataBuffer;
        private readonly IVsEditorAdaptersFactoryService _adapters;
        private readonly IVsTextManager _textManager;
        private readonly JoinableTaskFactory _joinableTaskFactory;
        private readonly Action<int> _caretMoved;
        private readonly List<IWpfTextView> _views = new List<IWpfTextView>();
        private IConnectionPoint? _connectionPoint;
        private uint _cookie;
        private CancellationTokenSource? _pendingCaret;
        private int _suppressed;

        public SourceNavigation(
            IVsTextLines textLines,
            ITextBuffer dataBuffer,
            IVsEditorAdaptersFactoryService adapters,
            IVsTextManager textManager,
            JoinableTaskFactory joinableTaskFactory,
            Action<int> caretMoved)
        {
            _textLines = textLines;
            _dataBuffer = dataBuffer;
            _adapters = adapters;
            _textManager = textManager;
            _joinableTaskFactory = joinableTaskFactory;
            _caretMoved = caretMoved;
        }

        /// <summary>Tracks the text views open on the buffer now and later.</summary>
        public void Attach()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ErrorHandler.Succeeded(_textManager.EnumViews(_textLines, out IVsEnumTextViews views)) &&
                views is not null)
            {
                var batch = new IVsTextView[1];
                uint fetched = 0;
                while (views.Next(1, batch, ref fetched) == VSConstants.S_OK && fetched == 1)
                {
                    Track(batch[0]);
                }
            }

            if (_textManager is IConnectionPointContainer container)
            {
                Guid events = typeof(IVsTextManagerEvents2).GUID;
                container.FindConnectionPoint(ref events, out _connectionPoint);
                _connectionPoint?.Advise(this, out _cookie);
            }
        }

        /// <summary>Runs <paramref name="action"/> without reporting the caret moves it causes.</summary>
        public void WithoutCaretEvents(Action action)
        {
            _suppressed++;
            try
            {
                action();
            }
            finally
            {
                _suppressed--;
            }
        }

        public void Reveal(int start, int end)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ITextSnapshot snapshot = _dataBuffer.CurrentSnapshot;
            if (start < 0 || end > snapshot.Length || start >= end || snapshot[start] != '<')
            {
                return;
            }

            var element = new SnapshotSpan(snapshot, start, end - start);
            var startTag = new SnapshotSpan(snapshot, start, StartTagEnd(snapshot, start, end) - start);
            WithoutCaretEvents(() =>
            {
                foreach (IWpfTextView view in _views)
                {
                    SnapshotPoint? caret = view.Caret.Position.Point.GetPoint(_dataBuffer, PositionAffinity.Successor);
                    if (caret is null || !element.Contains(caret.Value))
                    {
                        var target = view.BufferGraph.MapUpToBuffer(
                            new SnapshotPoint(snapshot, start),
                            PointTrackingMode.Positive,
                            PositionAffinity.Successor,
                            view.TextBuffer);
                        if (target is not null)
                        {
                            view.Caret.MoveTo(target.Value);
                        }
                    }

                    foreach (SnapshotSpan span in view.BufferGraph.MapUpToBuffer(
                                 startTag,
                                 SpanTrackingMode.EdgeExclusive,
                                 view.TextBuffer))
                    {
                        view.ViewScroller.EnsureSpanVisible(span, EnsureSpanVisibleOptions.ShowStart);
                    }
                }
            });
        }

        /// <summary>The end of the start tag that begins at <paramref name="start"/>: after its unquoted '&gt;'.</summary>
        internal static int StartTagEnd(ITextSnapshot snapshot, int start, int end)
        {
            char quote = '\0';
            for (int index = start + 1; index < end; index++)
            {
                char character = snapshot[index];
                if (quote != '\0')
                {
                    if (character == quote)
                    {
                        quote = '\0';
                    }
                }
                else if (character is '"' or '\'')
                {
                    quote = character;
                }
                else if (character == '>')
                {
                    return index + 1;
                }
            }

            return end;
        }

        private void Track(IVsTextView vsView)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ErrorHandler.Failed(vsView.GetBuffer(out IVsTextLines buffer)) ||
                !ReferenceEquals(buffer, _textLines) ||
                _adapters.GetWpfTextView(vsView) is not IWpfTextView view ||
                _views.Contains(view))
            {
                return;
            }

            _views.Add(view);
            view.Caret.PositionChanged += OnCaretPositionChanged;
            view.Closed += OnViewClosed;
        }

        private void Untrack(IWpfTextView view)
        {
            view.Caret.PositionChanged -= OnCaretPositionChanged;
            view.Closed -= OnViewClosed;
            _views.Remove(view);
        }

        private void OnViewClosed(object sender, EventArgs args)
        {
            if (sender is IWpfTextView view)
            {
                Untrack(view);
            }
        }

        private void OnCaretPositionChanged(object sender, CaretPositionChangedEventArgs args)
        {
            SnapshotPoint? point = args.NewPosition.Point.GetPoint(_dataBuffer, PositionAffinity.Successor);
            if (_suppressed > 0 || point is null)
            {
                return;
            }

            int offset = point.Value.Position;
            var cancellation = new CancellationTokenSource();
            Interlocked.Exchange(ref _pendingCaret, cancellation)?.Cancel();
            _joinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await Task.Delay(CaretDebounceMilliseconds, cancellation.Token);
                    await _joinableTaskFactory.SwitchToMainThreadAsync(cancellation.Token);
                    _caretMoved(offset);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                finally
                {
                    Interlocked.CompareExchange(ref _pendingCaret, null, cancellation);
                    cancellation.Dispose();
                }
            }).FileAndForget("vs/mauidesigner/caret");
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Interlocked.Exchange(ref _pendingCaret, null)?.Cancel();
            if (_connectionPoint is not null && _cookie != 0)
            {
                _connectionPoint.Unadvise(_cookie);
            }

            _connectionPoint = null;
            foreach (IWpfTextView view in _views.ToArray())
            {
                Untrack(view);
            }
        }

        int IVsTextManagerEvents2.OnRegisterView(IVsTextView pView)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Track(pView);
            return VSConstants.S_OK;
        }

        int IVsTextManagerEvents2.OnRegisterMarkerType(int iMarkerType) => VSConstants.S_OK;

        int IVsTextManagerEvents2.OnUnregisterView(IVsTextView pView) => VSConstants.S_OK;

        int IVsTextManagerEvents2.OnUserPreferencesChanged2(
            VIEWPREFERENCES2[] pViewPrefs,
            FRAMEPREFERENCES2[] pFramePrefs,
            LANGPREFERENCES2[] pLangPrefs,
            FONTCOLORPREFERENCES2[] pColorPrefs) => VSConstants.S_OK;

        int IVsTextManagerEvents2.OnReplaceAllInFilesBegin() => VSConstants.S_OK;

        int IVsTextManagerEvents2.OnReplaceAllInFilesEnd() => VSConstants.S_OK;
    }
}
