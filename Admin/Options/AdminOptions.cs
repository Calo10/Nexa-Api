namespace NexaApi.Admin.Options;

public class AdminOptions
{
    public const string SectionName = "Admin";

    /// <summary>Known products. Products are feature-key prefixes (e.g. "nexthire.*").</summary>
    public List<ProductDefinition> Products { get; set; } = new();
}

public class ProductDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Color { get; set; }
}
