namespace MauiDesigner.Host.ProjectHosts
{
    /// <summary>
    /// A step of building a project-specific designer host (<see cref="ProjectHostBuilder"/>),
    /// for an IDE to show while the first open of a project waits for it. Reported only when
    /// a host is built (or another process is building it), never for a cache hit.
    /// </summary>
    public sealed class ProjectHostProgress
    {
        public ProjectHostProgress(string step, double? fraction = null)
        {
            Step = step;
            Fraction = fraction;
        }

        /// <summary>What is happening, as a short sentence for the user.</summary>
        public string Step { get; }

        /// <summary>How much of this step is done, from 0 to 1; <c>null</c> when unknown.</summary>
        public double? Fraction { get; }
    }
}
