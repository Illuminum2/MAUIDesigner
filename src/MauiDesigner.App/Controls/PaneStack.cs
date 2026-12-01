namespace MauiDesigner.App.Controls;

/// <summary>
/// Stacks <see cref="PaneSection"/>s vertically: expanded sections share the height,
/// collapsed ones shrink to their header. As an accordion, expanding a section
/// collapses the others.
/// </summary>
public sealed class PaneStack : Grid
{
    private bool _arranging;

    public bool IsAccordion { get; set; }

    protected override void OnChildAdded(Element child)
    {
        base.OnChildAdded(child);
        if (child is PaneSection section)
        {
            section.ExpandedChanged += OnSectionExpandedChanged;
            Arrange();
        }
    }

    protected override void OnChildRemoved(Element child, int oldLogicalIndex)
    {
        base.OnChildRemoved(child, oldLogicalIndex);
        if (child is PaneSection section)
        {
            section.ExpandedChanged -= OnSectionExpandedChanged;
            Arrange();
        }
    }

    private void OnSectionExpandedChanged(object? sender, EventArgs e)
    {
        if (_arranging)
        {
            return;
        }

        if (IsAccordion && sender is PaneSection { IsExpanded: true } expanded)
        {
            _arranging = true;
            try
            {
                foreach (PaneSection other in Sections().Where(section => section != expanded))
                {
                    other.IsExpanded = false;
                }
            }
            finally
            {
                _arranging = false;
            }
        }

        Arrange();
    }

    private IEnumerable<PaneSection> Sections() => Children.OfType<PaneSection>();

    private void Arrange()
    {
        PaneSection[] sections = Sections().ToArray();
        RowDefinitions.Clear();
        for (int row = 0; row < sections.Length; row++)
        {
            RowDefinitions.Add(new RowDefinition(sections[row].IsExpanded ? GridLength.Star : GridLength.Auto));
            SetRow((BindableObject)sections[row], row);
        }
    }
}
