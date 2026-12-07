using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Modules.Template.Domain;

internal sealed class TemplateEntity
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceType DeviceType { get; set; }
    public string? Description { get; set; }
    public bool BuiltIn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<TemplateVersion> Versions { get; set; } = [];
}

/// <summary>Immutable once created; changes create a new version so historical runs stay reproducible.</summary>
internal sealed class TemplateVersion
{
    public Guid Id { get; set; }
    public Guid TemplateId { get; set; }
    public int Version { get; set; }
    /// <summary>JSONB; validated by FieldDefinitionValidator before persisting.</summary>
    public string FieldsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
    public TemplateEntity? Template { get; set; }

    public IReadOnlyList<FieldDefinition> Fields =>
        JsonSerializer.Deserialize<List<FieldDefinition>>(FieldsJson, FactoryLabJson.Options) ?? [];

    public static string Serialize(IReadOnlyList<FieldDefinition> fields) => JsonSerializer.Serialize(fields, FactoryLabJson.Options);
}
