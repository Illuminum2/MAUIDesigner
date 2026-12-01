using System.Diagnostics;

namespace MauiDesigner.App.Common;

/// <summary>Logs how long designer operations take against their budget (Debug builds only).</summary>
public static class DesignerPerformance
{
    [Conditional("DEBUG")]
    public static void Report(string operation, TimeSpan elapsed, int budgetMilliseconds)
    {
        string outcome = elapsed.TotalMilliseconds <= budgetMilliseconds ? "PASS" : "MISS";
        Console.WriteLine(
            $"[DesignerPerformance] {outcome} {operation} " +
            $"{elapsed.TotalMilliseconds:F2} ms / {budgetMilliseconds} ms");
    }
}
