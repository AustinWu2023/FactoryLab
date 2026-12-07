namespace FactoryLab.Modules.Factory.Domain;

internal sealed class FactoryEntity
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public List<ProductionLine> Lines { get; set; } = [];
}

internal sealed class ProductionLine
{
    public Guid Id { get; set; }
    public Guid FactoryId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public FactoryEntity? Factory { get; set; }
    public List<Station> Stations { get; set; } = [];
}

internal sealed class Station
{
    public Guid Id { get; set; }
    public Guid LineId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public ProductionLine? Line { get; set; }
}
