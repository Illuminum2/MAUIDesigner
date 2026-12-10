using MauiDesigner.App.Catalog;
using MauiDesigner.Core.Documents;
using Microsoft.Maui.Platform;

namespace MauiDesigner.App.Rendering;

/// <summary>
/// In project-host mode third-party controls render for real. MAUI creates their handlers
/// only when the canvas attaches them, inside a property setter that nothing above
/// catches, so a control without a registered handler (MAUI's <c>HandlerNotFoundException</c>)
/// or with one that fails would end the process. The probe creates the handler and measures
/// the view up front, then disconnects it again; the canvas shows a design-time placeholder
/// instead of a control that fails.
/// </summary>
public static class DesignerHandlerProbe
{
    public static bool TryGetPlaceholderReason(
        ControlTypeId controlType,
        View view,
        out string? reason)
    {
        ArgumentNullException.ThrowIfNull(view);
        reason = null;
        if (!DesignerControlSafetyPolicy.RequiresHandlerProbe(
                controlType,
                DesignerPackageRuntime.IsProjectHost()) ||
            FindMauiContext() is not IMauiContext context)
        {
            return false;
        }

        try
        {
            _ = view.ToHandler(context);
            _ = ((IView)view).Measure(double.PositiveInfinity, double.PositiveInfinity);
            return false;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            reason = DesignerControlSafetyPolicy.HandlerFailureReason(
                view.GetType().Name,
                HasNoHandler(context, view)
                    ? null
                    : exception.InnerException?.Message ?? exception.Message);
            return true;
        }
        finally
        {
            Disconnect(view);
        }
    }

    private static IMauiContext? FindMauiContext()
    {
        IMauiContext? windowContext = Application.Current?.Windows
            .Select(window => window.Handler?.MauiContext)
            .FirstOrDefault(context => context is not null);
        if (windowContext is not null)
        {
            return windowContext;
        }

        return IPlatformApplication.Current?.Services is IServiceProvider services
            ? new MauiContext(services)
            : null;
    }

    private static bool HasNoHandler(IMauiContext context, View view)
    {
        try
        {
            return context.Handlers.GetHandlerType(view.GetType()) is null;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            return false;
        }
    }

    private static void Disconnect(View view)
    {
        try
        {
            ((IView)view).DisconnectHandlers();
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            // The view is replaced by a placeholder or gets a new handler when attached.
        }
    }

    private static bool IsRecoverable(Exception exception) =>
        exception is not OutOfMemoryException and
        not StackOverflowException and
        not AccessViolationException and
        not AppDomainUnloadedException;
}
