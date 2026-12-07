using System.Text.RegularExpressions;

namespace FactoryLab.SharedKernel;

/// <summary>
/// Codes that appear in MQTT topics. RabbitMQ maps MQTT '/' to AMQP '.', so '/', '.', '+', '#'
/// (and whitespace) are forbidden to keep the MQTT ⇄ AMQP mapping unambiguous.
/// </summary>
public static partial class TopicSafeCode
{
    public const int MaxLength = 64;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex Pattern();

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    public const string Rule = "只允許英數字、'-'、'_'，長度 1-64（禁止 '/', '.', '+', '#'）。";
}
