using System.Text.RegularExpressions;
using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Validation;

public static partial class FieldDefinitionValidator
{
    public const int MaxFields = 100;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex FieldName();

    private static readonly HashSet<string> StateKeys =
        [.. Enum.GetNames<MachineState>(), "default"];

    public static ValidationErrors Validate(IReadOnlyList<FieldDefinition>? fields)
    {
        var errors = new ValidationErrors();
        if (fields is null || fields.Count == 0) { errors.Add("fields", "至少需要一個欄位。"); return errors; }
        if (fields.Count > MaxFields) errors.Add("fields", $"欄位數不可超過 {MaxFields}。");

        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < fields.Count; i++)
        {
            var f = fields[i];
            var key = $"fields[{i}]";
            if (f is null) { errors.Add(key, "欄位不可為 null。"); continue; }
            if (!FieldName().IsMatch(f.Name ?? "")) errors.Add($"{key}.name", "欄位名稱需以英文字母開頭，只含英數字與 '_'，最長 64。");
            else if (!names.Add(f.Name!)) errors.Add($"{key}.name", $"欄位名稱 '{f.Name}' 重複。");
            if (f.Min is { } min && f.Max is { } max && min > max) errors.Add(key, "min 不可大於 max。");
            if (f.Decimals is < 0 or > 10) errors.Add($"{key}.decimals", "decimals 必須介於 0-10。");
            if (f.Generator is null) { errors.Add($"{key}.generator", "必須指定 generator。"); continue; }
            ValidateGenerator(f, $"{key}.generator", errors);
        }
        return errors;
    }

    private static void ValidateGenerator(FieldDefinition f, string key, ValidationErrors errors)
    {
        var g = f.Generator;
        bool numeric = f.DataType is FieldDataType.Number or FieldDataType.Integer;
        switch (g.Kind)
        {
            case GeneratorKind.Constant:
                if (g.Value is null && g.Text is null) errors.Add(key, "Constant 需要 value 或 text。");
                if (f.DataType == FieldDataType.String && g.Text is null) errors.Add(key, "String 欄位的 Constant 需要 text。");
                break;
            case GeneratorKind.Random:
                if (g.Min is null || g.Max is null) errors.Add(key, "Random 需要 min 與 max。");
                else if (g.Min > g.Max) errors.Add(key, "Random 的 min 不可大於 max。");
                if (f.DataType == FieldDataType.String) errors.Add(key, "String 欄位請使用 Enum 或 Constant。");
                break;
            case GeneratorKind.Increment:
                if (!numeric) errors.Add(key, "Increment 只能用於數值欄位。");
                if (g.Step is null or 0) errors.Add(key, "Increment 需要非 0 的 step。");
                if (g.Min is { } imin && g.Max is { } imax && imin > imax) errors.Add(key, "Increment 的 min 不可大於 max。");
                break;
            case GeneratorKind.Linear:
                if (!numeric) errors.Add(key, "Linear 只能用於數值欄位。");
                if (g.Slope is null) errors.Add(key, "Linear 需要 slope（每秒變化量）。");
                break;
            case GeneratorKind.Sine:
                if (!numeric) errors.Add(key, "Sine 只能用於數值欄位。");
                if (g.PeriodSeconds is null or <= 0) errors.Add(key, "Sine 需要大於 0 的 periodSeconds。");
                if (g.Amplitude is null) errors.Add(key, "Sine 需要 amplitude。");
                break;
            case GeneratorKind.Enum:
                if (g.Values is not { Count: > 0 }) errors.Add(key, "Enum 需要至少一個 values。");
                else if (g.Values.Count > 100) errors.Add(key, "Enum values 不可超過 100 個。");
                if (f.DataType != FieldDataType.String) errors.Add(key, "Enum 只能用於 String 欄位。");
                break;
            case GeneratorKind.StateDriven:
                if (g.StateValues is not { Count: > 0 }) errors.Add(key, "StateDriven 需要 stateValues。");
                else foreach (var k in g.StateValues.Keys.Where(k => !StateKeys.Contains(k)))
                    errors.Add(key, $"StateDriven 狀態 '{k}' 無效，允許：{string.Join(", ", StateKeys)}。");
                if (f.DataType == FieldDataType.String) errors.Add(key, "StateDriven 不支援 String 欄位。");
                if (g.Noise is < 0) errors.Add(key, "noise 不可為負值。");
                break;
            case GeneratorKind.ProductionCount:
                if (f.DataType != FieldDataType.Integer) errors.Add(key, "ProductionCount 只能用於 Integer 欄位。");
                break;
            default:
                errors.Add(key, $"不支援的 generator kind '{g.Kind}'。");
                break;
        }
    }
}
