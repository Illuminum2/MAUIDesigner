namespace Contoso.App.Models;

public sealed record Product(string Name, decimal Price, bool InStock)
{
    public Category? Category { get; init; }
}

public sealed class Category
{
    public string Name { get; set; } = string.Empty;
}
