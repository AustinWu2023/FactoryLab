using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Components;

namespace FactoryLab.Web.Services;

/// <summary>
/// Renders model answers as Markdown. Raw HTML is escaped and only http(s)/relative links survive,
/// because the text comes from an LLM that may echo user- or device-supplied strings.
/// </summary>
public static class ChatMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseEmphasisExtras()
        .Build();

    public static MarkupString ToHtml(string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            if (!IsSafe(link.Url)) link.Url = "#";
        }
        return new MarkupString(document.ToHtml(Pipeline));
    }

    internal static bool IsSafe(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        if (!Uri.TryCreate(url.Trim(), UriKind.RelativeOrAbsolute, out var uri)) return false;
        return !uri.IsAbsoluteUri ? !url.TrimStart().StartsWith("//", StringComparison.Ordinal) : uri.Scheme is "http" or "https";
    }
}
