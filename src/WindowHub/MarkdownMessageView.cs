// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.Tables;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using WinInline = Microsoft.UI.Xaml.Documents.Inline;

namespace WindowHub;

/// <summary>
/// Native WinUI, non-executable Markdown renderer. Original Markdown text stays in SQLite.
/// No WebView, HTML execution, image fetch, script, or remote asset loading.
/// </summary>
internal static class MarkdownMessageView
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    private static SolidColorBrush Brush(byte r, byte g, byte b)
        => new(Color.FromArgb(255, r, g, b));

    public static UIElement Build(string markdown, bool dark, double bodyFontSize = 13,
        bool explore = false, Action<string>? onExploreTopic = null)
    {
        // Explore image search markers never appear as raw text; images render from a verified media card.
        if (explore) markdown = ExploreMediaService.StripImageDirectives(markdown);
        // Limit pathological input rendering, while keeping all original content in storage and copy.
        if (markdown.Length > 120_000)
            return new TextBlock { Text = markdown, TextWrapping = TextWrapping.Wrap, FontSize = bodyFontSize };

        try
        {
            var doc = Markdown.Parse(markdown, Pipeline);
            return BuildBlocks(doc, dark, bodyFontSize, explore, onExploreTopic);
        }
        catch (Exception)
        {
            // Malformed or future Markdown syntax must never crash the conversation.
            return new TextBlock { Text = markdown, TextWrapping = TextWrapping.Wrap, FontSize = bodyFontSize };
        }
    }

    private static StackPanel BuildBlocks(IEnumerable<Markdig.Syntax.Block> blocks, bool dark,
        double bodyFontSize, bool explore = false, Action<string>? onExploreTopic = null)
    {
        var stack = new StackPanel { Spacing = 4 };
        foreach (var block in blocks)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    stack.Children.Add(BuildText(heading.Inline, dark, 22 - Math.Min(heading.Level, 6) * 1.5,
                        heading.Level <= 3, explore, onExploreTopic));
                    break;
                case ParagraphBlock paragraph:
                    if (explore)
                        stack.Children.Add(BuildText(paragraph.Inline, dark, bodyFontSize,
                            explore: true, onExploreTopic: onExploreTopic));
                    else
                        stack.Children.Add(ChatVisuals.BuildParagraphWithImages(paragraph.Inline, dark,
                            () => BuildText(paragraph.Inline, dark, bodyFontSize)));
                    break;
                case FencedCodeBlock fenced:
                    var language = (fenced.Info ?? "").Trim().Split(' ')[0].ToLowerInvariant();
                    var source = fenced.Lines.ToString();
                    if (language == "mermaid" && ChatVisuals.TryBuildMermaid(source, dark, out var diagram))
                        stack.Children.Add(diagram);
                    else if ((language == "chart" || language == "barchart") &&
                             ChatVisuals.TryBuildChart(source, dark, out var chart))
                        stack.Children.Add(chart);
                    else
                        stack.Children.Add(BuildCode(source, fenced.Info ?? "", dark));
                    break;
                case CodeBlock code:
                    stack.Children.Add(BuildCode(code.Lines.ToString(), "", dark));
                    break;
                case ListBlock list:
                    stack.Children.Add(BuildList(list, dark, bodyFontSize, explore, onExploreTopic));
                    break;
                case QuoteBlock quote:
                    stack.Children.Add(new Border
                    {
                        BorderThickness = new Thickness(3, 0, 0, 0),
                        BorderBrush = Brush(77, 142, 201),
                        Padding = new Thickness(10, 2, 0, 2),
                        Child = BuildBlocks(quote, dark, bodyFontSize, explore, onExploreTopic)
                    });
                    break;
                case Table table:
                    stack.Children.Add(BuildTable(table, dark, bodyFontSize, explore, onExploreTopic));
                    break;
                case ThematicBreakBlock:
                    stack.Children.Add(new Border
                    {
                        Background = dark ? Brush(80, 90, 103) : Brush(207, 218, 229),
                        Height = 1,
                        Margin = new Thickness(0, 6, 0, 6)
                    });
                    break;
                case HtmlBlock html:
                    // Literal text only; HTML and inline script are never interpreted.
                    stack.Children.Add(new TextBlock
                    {
                        Text = html.Lines.ToString(), TextWrapping = TextWrapping.Wrap,
                        FontSize = bodyFontSize
                    });
                    break;
                case ContainerBlock container:
                    stack.Children.Add(BuildBlocks(container, dark, bodyFontSize, explore, onExploreTopic));
                    break;
            }
        }
        return stack;
    }

    private static RichTextBlock BuildText(ContainerInline? inline, bool dark,
        double fontSize = 13, bool title = false, bool explore = false,
        Action<string>? onExploreTopic = null)
    {
        var rich = new RichTextBlock
        {
            FontSize = fontSize,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = dark ? Brush(228, 234, 243) : Brush(36, 49, 67)
        };
        if (explore)
        {
            rich.FontFamily = new FontFamily("Segoe UI Variable Text");
            rich.LineHeight = Math.Round(fontSize * 1.8, 1);
        }
        if (title) rich.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        var paragraph = new Microsoft.UI.Xaml.Documents.Paragraph
        {
            Margin = new Thickness(0)
        };
        var topicLinks = new Dictionary<DependencyObject, (Hyperlink Link, Flyout Popup)>();
        Hyperlink? activeHover = null;
        void RegisterTopic(Hyperlink link, Run run, string name)
        {
            if (onExploreTopic is null) return;
            var popup = CreateExploreTopicFlyout(name, onExploreTopic);
            topicLinks[link] = (link, popup);
            topicLinks[run] = (link, popup);
            link.Click += (_, _) => popup.ShowAt(rich);
            link.GotFocus += (_, _) => popup.ShowAt(rich);
        }

        if (inline is not null)
            AddInlines(paragraph.Inlines, inline, explore, onExploreTopic, RegisterTopic);
        rich.Blocks.Add(paragraph);

        if (explore && topicLinks.Count > 0)
        {
            rich.PointerMoved += (_, e) =>
            {
                var mouse = e.GetCurrentPoint(rich).Position;
                var hit = rich.GetPositionFromPoint(mouse);
                if (hit is null || hit.Parent is not DependencyObject parent ||
                    !topicLinks.TryGetValue(parent, out var choice))
                {
                    activeHover = null;
                    return;
                }
                if (ReferenceEquals(activeHover, choice.Link)) return;
                activeHover = choice.Link;
                choice.Popup.ShowAt(rich,
                    new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
                    {
                        Position = mouse,
                        Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom
                    });
            };
            rich.PointerExited += (_, _) => activeHover = null;
        }
        return rich;
    }

    private static StackPanel BuildList(ListBlock list, bool dark, double bodyFontSize,
        bool explore = false, Action<string>? onExploreTopic = null)
    {
        var result = new StackPanel { Spacing = 3 };
        var index = 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var line = new Grid { ColumnSpacing = 6 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var marker = new TextBlock
            {
                Text = list.IsOrdered ? (index++).ToString() + "." : "•",
                MinWidth = 16,
                FontSize = bodyFontSize
            };
            line.Children.Add(marker);
            var content = BuildBlocks(item, dark, bodyFontSize, explore, onExploreTopic);
            Grid.SetColumn(content, 1);
            line.Children.Add(content);
            result.Children.Add(line);
        }
        return result;
    }

    private static UIElement BuildTable(Table table, bool dark, double bodyFontSize,
        bool explore = false, Action<string>? onExploreTopic = null)
    {
        var rows = table.OfType<TableRow>().ToList();
        if (rows.Count == 0) return new TextBlock { Text = "" };
        var columnCount = Math.Min(20, rows.Max(r => r.OfType<TableCell>().Count()));
        if (columnCount == 0) return new TextBlock { Text = "" };
        var grid = new Grid { RowSpacing = 1, ColumnSpacing = 1 };
        for (var c = 0; c < columnCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cells = rows[r].OfType<TableCell>().Take(columnCount).ToArray();
            for (var c = 0; c < cells.Length; c++)
            {
                var cell = new Border
                {
                    Background = dark
                        ? Brush(r == 0 ? (byte)54 : (byte)37, 46, 62)
                        : Brush(r == 0 ? (byte)225 : (byte)247, 243, 250),
                    BorderBrush = dark ? Brush(75, 87, 105) : Brush(211, 221, 233),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 6, 8, 6),
                    MinWidth = 70,
                    MaxWidth = 440,
                    Child = BuildBlocks(cells[c], dark, bodyFontSize, explore, onExploreTopic)
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        return new ScrollViewer
        {
            Content = grid,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
    }

    private static UIElement BuildCode(string content, string language, bool dark)
    {
        var frame = new StackPanel { Spacing = 3, Padding = new Thickness(6) };
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(language) ? UiLanguage.T("Kod") : language.Trim().Split(' ')[0],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(label);
        var copy = new Button { Content = UiLanguage.T("Kodu kopyala"), FontSize = 11, Padding = new Thickness(6, 3, 6, 3) };
        copy.Click += (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(content);
            Clipboard.SetContent(data);
            copy.Content = UiLanguage.T("Kopyalandı ✓");
        };
        Grid.SetColumn(copy, 1);
        header.Children.Add(copy);
        frame.Children.Add(header);
        var text = new TextBox
        {
            Text = content,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            MaxHeight = 250,
            MinHeight = 0,
            Padding = new Thickness(6, 4, 6, 4),
            IsSpellCheckEnabled = false
        };
        frame.Children.Add(text);
        return new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = dark ? Brush(76, 89, 109) : Brush(207, 220, 235),
            Background = dark ? Brush(28, 34, 45) : Brush(243, 247, 253),
            Child = frame
        };
    }

    private static void AddInlines(InlineCollection target, ContainerInline source,
        bool explore = false, Action<string>? onExploreTopic = null,
        Action<Hyperlink, Run, string>? registerTopic = null)
    {
        for (var inline = source.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    if (explore)
                        AddExploreLiteral(target, literal.Content.ToString(), onExploreTopic, registerTopic);
                    else
                        target.Add(new Run { Text = literal.Content.ToString() });
                    break;
                case CodeInline code:
                    target.Add(new Run { Text = code.Content, FontFamily = new FontFamily("Consolas") });
                    break;
                case EmphasisInline emphasis:
                    var emphasisContainer = emphasis.DelimiterCount >= 2
                        ? (Span)new Bold() : new Italic();
                    AddInlines(emphasisContainer.Inlines, emphasis, explore, onExploreTopic, registerTopic);
                    target.Add(emphasisContainer);
                    break;
                case LinkInline link when !explore && !link.IsImage &&
                    Uri.TryCreate(link.Url, UriKind.Absolute, out var safeUri) &&
                    (safeUri.Scheme == Uri.UriSchemeHttps || safeUri.Scheme == Uri.UriSchemeHttp || safeUri.Scheme == Uri.UriSchemeMailto):
                    var hyperlink = new Hyperlink { NavigateUri = safeUri };
                    AddInlines(hyperlink.Inlines, link, explore, onExploreTopic, registerTopic);
                    target.Add(hyperlink);
                    break;
                case LinkInline link:
                    if (link.IsImage && !explore) target.Add(new Run { Text = UiLanguage.T("[Görsel bağlantısı]") });
                    else if (!link.IsImage) AddInlines(target, link, explore, onExploreTopic, registerTopic);
                    break;
                case LineBreakInline lineBreak:
                    // Preserve model-authored line arrangement in narrow conversation panels.
                    target.Add(new Run { Text = "\n" });
                    break;
                case HtmlInline html:
                    target.Add(new Run { Text = html.Tag });
                    break;
                case ContainerInline nested:
                    AddInlines(target, nested, explore, onExploreTopic, registerTopic);
                    break;
                default:
                    // Unsupported inline syntax is displayed literally where available.
                    break;
            }
        }
    }
    // Only explicit model-authored topic markers become clickable. Ordinary bold text
    // stays ordinary; pasted URLs / arbitrary model links never open a browser.
    private static readonly Regex ExploreTopicPattern = new(
        @"⟦konu:([^⟦⟧\r\n]{2,55})⟧",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static void AddExploreLiteral(InlineCollection target, string literal,
        Action<string>? onExploreTopic,
        Action<Hyperlink, Run, string>? registerTopic)
    {
        var position = 0;
        foreach (Match match in ExploreTopicPattern.Matches(literal))
        {
            var before = literal[position..match.Index];
            if (before.Length != 0) target.Add(new Run { Text = before });
            var label = match.Groups[1].Value.Trim();
            if (label.Length is < 2 or > 55 ||
                label.Contains("http", StringComparison.OrdinalIgnoreCase))
                target.Add(new Run { Text = match.Value });
            else if (onExploreTopic is null)
                target.Add(new Bold
                {
                    Inlines = { new Run { Text = label, Foreground = Brush(37, 113, 174) } }
                });
            else
            {
                // A genuine inline Hyperlink shares the same typographic baseline
                // as surrounding text; NavigateUri is NEVER set, so no browser opens.
                var run = new Run { Text = label };
                var link = new Hyperlink
                {
                    Foreground = Brush(37, 113, 174),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    UnderlineStyle = UnderlineStyle.None
                };
                link.Inlines.Add(run);
                target.Add(link);
                registerTopic?.Invoke(link, run, label);
            }
            position = match.Index + match.Length;
        }
        if (position < literal.Length)
            target.Add(new Run { Text = literal[position..] });
    }

    private static Flyout CreateExploreTopicFlyout(string topic, Action<string> send)
    {
        var question = ExploreTopicQuestions.Preview(topic);
        var content = new StackPanel { Spacing = 12, Width = 335 };
        content.Children.Add(new TextBlock
        {
            Text = UiLanguage.T("Bunu merak ediyor musun?"),
            FontSize = 15, TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(95, 109, 125)
        });
        content.Children.Add(new TextBlock
        {
            Text = question, FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        var ask = new Button
        {
            Content = UiLanguage.T("Bunu sor"), FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(14, 8, 14, 8)
        };
        content.Children.Add(ask);
        var popup = new Flyout
        {
            Content = content,
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom
        };
        ask.Click += (_, _) =>
        {
            popup.Hide();
            send(topic);
        };
        return popup;
    }
}
