// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace WindowHub;

/// <summary>
/// Native, non-scripted previews for supported images, simple linear Mermaid flows,
/// and small bar charts. Never executes HTML, JavaScript, or external Mermaid code.
/// </summary>
internal static class ChatVisuals
{
    // Every image request is explicit (button click), anonymous and limited. Connect to
    // the DNS-validated public IP rather than resolving twice (DNS rebinding protection).
    private static readonly HttpClient Images = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(6),
        ConnectCallback = async (context, cancellation) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellation);
            if (addresses.Length == 0 || addresses.Any(ip => !IsPublicAddress(ip)))
                throw new HttpRequestException(UiLanguage.T("Görsel sunucusunun ağ adresi güvenli değil."));

            Exception? lastError = null;
            foreach (var address in addresses)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellation);
                    // NetworkStream takes ownership; do not dispose the connected socket here.
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException ex) { lastError = ex; socket.Dispose(); }
                catch { socket.Dispose(); throw; }
            }
            throw new HttpRequestException(UiLanguage.T("Görsel sunucusuna bağlanılamadı."), lastError);
        }
    })
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] != 0 && b[0] != 10 && b[0] != 127 && b[0] < 224 &&
                   !(b[0] == 169 && b[1] == 254) &&
                   !(b[0] == 172 && b[1] >= 16 && b[1] <= 31) &&
                   !(b[0] == 192 && (b[1] == 168 || b[1] == 0)) &&
                   !(b[0] == 100 && b[1] >= 64 && b[1] <= 127) &&
                   !(b[0] == 198 && (b[1] == 18 || b[1] == 19 || (b[1] == 51 && b[2] == 100))) &&
                   !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        }
        // Only global unicast IPv6; reject local, multicast and reserved ranges.
        return address.AddressFamily == AddressFamily.InterNetworkV6 &&
               (b[0] & 0xE0) == 0x20 && !address.IsIPv6LinkLocal &&
               !address.IsIPv6SiteLocal && !address.IsIPv6Multicast;
    }

    private static SolidColorBrush Ink(bool dark) => new(
        dark ? Color.FromArgb(255, 220, 230, 244) : Color.FromArgb(255, 45, 58, 77));

    private static SolidColorBrush Outline(bool dark) => new(
        dark ? Color.FromArgb(255, 86, 108, 134) : Color.FromArgb(255, 191, 204, 221));

    private static SolidColorBrush Surface(bool dark) => new(
        dark ? Color.FromArgb(255, 37, 46, 61) : Color.FromArgb(255, 245, 248, 253));

    public static UIElement BuildAttachmentChip(ChatAttachment attachment)
    {
        var view = new StackPanel
        {
            Spacing = 3, MaxWidth = 180, HorizontalAlignment = HorizontalAlignment.Center
        };
        if (attachment.Kind == "image")
        {
            var thumbnail = new Image
            {
                Width = 80, Height = 58, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            view.Children.Add(thumbnail);
            _ = LoadDataPreviewAsync(thumbnail, attachment.DataUrl);
        }
        view.Children.Add(new TextBlock
        {
            Text = attachment.Name + " ×", TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 175, FontSize = 11
        });
        return view;
    }

    private static async Task LoadDataPreviewAsync(Image target, string dataUrl)
    {
        try
        {
            var comma = dataUrl.IndexOf(',');
            if (comma < 0 || comma > 100 || !dataUrl.StartsWith("data:image/", StringComparison.Ordinal))
                return;
            var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
            if (bytes.Length > 6 * 1024 * 1024) return;
            await ShowBytesAsync(target, bytes);
        }
        catch (Exception)
        {
            // Preview failure must not prevent sending an otherwise valid attachment.
        }
    }

    private static async Task ShowBytesAsync(Image target, byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        target.Source = bitmap;
    }

    // Load only after a click: unknown web links must not trigger silent tracking requests.
    public static UIElement BuildParagraphWithImages(ContainerInline? inline, bool dark, Func<UIElement> fallback)
    {
        if (inline is null) return fallback();
        var images = new List<(Uri url, string alt)>();
        var otherContent = false;
        for (var child = inline.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is LinkInline link && link.IsImage && TryRemoteImage(link.Url, out var url))
            {
                var alternative = link.FirstChild is LiteralInline literal
                    ? literal.Content.ToString() : UiLanguage.T("Görsel");
                images.Add((url, alternative.Length <= 120 ? alternative : alternative[..120]));
            }
            else otherContent = true;
        }
        if (images.Count == 0) return fallback();
        var stack = new StackPanel { Spacing = 7 };
        if (otherContent) stack.Children.Add(fallback());
        foreach (var (url, alt) in images.Take(4))
        {
            var preview = new StackPanel { Spacing = 5 };
            preview.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(alt) ? UiLanguage.T("Görsel") : alt,
                Foreground = Ink(dark), FontSize = 12, TextWrapping = TextWrapping.Wrap
            });
            var image = new Image
            {
                MaxWidth = 400, MaxHeight = 300, Stretch = Stretch.Uniform,
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var load = new Button { Content = UiLanguage.T("Görseli yükle"), FontSize = 11 };
            load.Click += async (_, _) =>
            {
                load.IsEnabled = false;
                load.Content = UiLanguage.T("Görsel yükleniyor...");
                try
                {
                    await ShowBytesAsync(image, await DownloadRemoteBytesAsync(url));
                    image.Visibility = Visibility.Visible;
                    load.Visibility = Visibility.Collapsed;
                }
                catch (HttpRequestException ex) when (ex.StatusCode is not null)
                {
                    load.Content = string.Format(UiLanguage.T("Görsel HTTP {0} · Yeniden dene"), (int)ex.StatusCode.Value);
                    load.IsEnabled = true;
                }
                catch (InvalidDataException)
                {
                    load.Content = UiLanguage.T("Görsel bağlantısı, türü veya boyutu desteklenmiyor · Yeniden dene");
                    load.IsEnabled = true;
                }
                catch (TaskCanceledException)
                {
                    load.Content = UiLanguage.T("Görsel bağlantısı zaman aşımına uğradı · Yeniden dene");
                    load.IsEnabled = true;
                }
                catch (Exception)
                {
                    load.Content = UiLanguage.T("Görsel bağlantısı başarısız · Yeniden dene");
                    load.IsEnabled = true;
                }
            };
            preview.Children.Add(load);
            preview.Children.Add(image);
            stack.Children.Add(preview);
        }
        return stack;
    }


    // Explore cards have no click-through URL, and use the same bounded/validated
    // image downloader as normal message previews, but load automatically.
    public static UIElement BuildExploreMedia(ExploreMedia media, bool dark)
    {
        if (!ExploreMediaService.IsVerifiedMedia(media))
            return new TextBlock { Text = UiLanguage.T("Görsel kaynağı doğrulanamadı.") };

        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(new TextBlock
        {
            Text = media.Title,
            FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Foreground = Ink(dark)
        });
        var image = new Image
        {
            MaxWidth = 540, MaxHeight = 360,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed
        };
        content.Children.Add(image);
        var status = new TextBlock
        {
            Text = UiLanguage.T("Görsel yükleniyor…"), FontSize = 13,
            Foreground = Ink(dark), TextWrapping = TextWrapping.Wrap
        };
        content.Children.Add(status);
        var attribution = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
            Foreground = Ink(dark), FontSize = 12
        };
        content.Children.Add(attribution);
        _ = LoadExploreImageAsync(image, status, attribution, media);
        return new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = Outline(dark),
            Background = Surface(dark),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = content
        };
    }

    private static async Task LoadExploreImageAsync(Image image, TextBlock status,
        TextBlock attribution, ExploreMedia candidate)
    {
        try
        {
            var media = await ExploreMediaService.RevalidateAsync(candidate);
            if (media is null)
            {
                status.Text = UiLanguage.T("Görsel kaynağı doğrulanamadı.");
                return;
            }
            var lines = new List<string>
            {
                media.WorkTitle,
                UiLanguage.T("Kaynak: ") + media.SourceUrl,
                UiLanguage.T("Atıf: ") + media.Author,
                UiLanguage.T(" · Lisans: ").TrimStart(' ', '·', ' ') + media.License + " — " + media.LicenseUrl,
                UiLanguage.T("Wikimedia küçük resmi; uygulama görseli değiştirmez.")
            };
            if (media.Credit.Length > 0) lines.Add(UiLanguage.T("Kaynak bilgisi: ") + media.Credit);
            if (media.Attribution.Length > 0) lines.Add(UiLanguage.T("İstenen atıf: ") + media.Attribution);
            if (media.Notices.Length > 0) lines.Add(media.Notices);
            attribution.Text = string.Join("\n", lines);
            // Do not reuse stale bytes or follow a redirect to another file.
            var bytes = await DownloadRemoteBytesAsync(new Uri(media.ImageUrl), exploreOnly: true);
            await ShowBytesAsync(image, bytes);
            image.Visibility = Visibility.Visible;
            status.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            status.Text = UiLanguage.T("Görsel şu anda yüklenemiyor. Kaynak bilgisi korundu.");
        }
    }

    private static bool TryRemoteImage(string? raw, out Uri url)
    {
        url = null!;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 2048 ||
            !Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 ||
            uri.Port != 443 || uri.HostNameType != UriHostNameType.Dns)
            return false;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host == "localhost" || host.EndsWith(".localhost") ||
            host.EndsWith(".local") || host.EndsWith(".internal") ||
            host.EndsWith(".lan") || !host.Contains('.'))
            return false;
        url = uri;
        return true;
    }

    private static async Task<byte[]> DownloadRemoteBytesAsync(Uri url, bool exploreOnly = false)
    {
        // Never download images automatically or follow arbitrary redirects.
        // Each hop must pass the same HTTPS/hostname validation.
        var current = url;
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            if (exploreOnly && !ExploreMediaService.IsAllowedImageUri(current.AbsoluteUri))
                throw new InvalidDataException("Explore image redirect was outside the approved source.");
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd("WindowHub/0.1.5");
            request.Headers.Accept.ParseAdd("image/png, image/jpeg, image/webp, image/gif");
            using var response = await Images.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

            if ((int)response.StatusCode is >= 300 and < 400)
            {
                var location = response.Headers.Location;
                if (exploreOnly || redirects == 3 || location is null ||
                    !Uri.TryCreate(current, location, out var next) ||
                    !TryRemoteImage(next.AbsoluteUri, out var safeNext))
                    throw new InvalidDataException("Unsafe or excessive image redirect.");
                current = safeNext;
                continue;
            }

            response.EnsureSuccessStatusCode();
            var media = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
            if (media != "image/png" && media != "image/jpeg" &&
                media != "image/webp" && media != "image/gif")
                throw new InvalidDataException("Unsupported image media type.");
            if (response.Content.Headers.ContentLength > 4 * 1024 * 1024)
                throw new InvalidDataException("Image exceeds preview limit.");

            await using var stream = await response.Content.ReadAsStreamAsync();
            await using var memory = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer)) > 0)
            {
                if (memory.Length + count > 4 * 1024 * 1024)
                    throw new InvalidDataException("Image exceeds preview limit.");
                memory.Write(buffer, 0, count);
            }
            return memory.ToArray();
        }
        throw new InvalidDataException("Too many image redirects.");
    }

    private static readonly Regex Arrow = new(
        @"^\s*(?<a>[A-Za-z][\w-]{0,18})(?:\[(?<al>[^\]\r\n]{1,64})\]|\((?<al>[^\)\r\n]{1,64})\))?\s*-->\s*(?<b>[A-Za-z][\w-]{0,18})(?:\[(?<bl>[^\]\r\n]{1,64})\]|\((?<bl>[^\)\r\n]{1,64})\))?\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool TryBuildMermaid(string source, bool dark, out UIElement result)
    {
        result = null!;
        if (source.Length > 2000) return false;
        var lines = source.Replace("\r", "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 || lines.Length > 13) return false;
        var orientation = lines[0].ToLowerInvariant();
        if (!orientation.StartsWith("flowchart ", StringComparison.Ordinal) &&
            !orientation.StartsWith("graph ", StringComparison.Ordinal)) return false;
        var direction = orientation.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (direction != "td" && direction != "tb" && direction != "lr") return false;
        var nodes = new List<string>();
        string? last = null;
        for (var i = 1; i < lines.Length; i++)
        {
            var edge = Arrow.Match(lines[i]);
            if (!edge.Success) return false; // No misleading rendering of unsupported branches.
            var from = edge.Groups["a"].Value;
            var to = edge.Groups["b"].Value;
            if (last is not null && from != last) return false;
            if (last is null) nodes.Add(edge.Groups["al"].Success ? edge.Groups["al"].Value : from);
            nodes.Add(edge.Groups["bl"].Success ? edge.Groups["bl"].Value : to);
            last = to;
        }
        if (nodes.Count < 2) return false;
        var horizontal = direction == "lr";
        var flow = new StackPanel
        {
            Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = 4
        };
        for (var i = 0; i < nodes.Count; i++)
        {
            if (i > 0) flow.Children.Add(new TextBlock
            {
                Text = horizontal ? "→" : "↓", FontSize = 18, Foreground = Ink(dark),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            flow.Children.Add(new Border
            {
                BorderBrush = Outline(dark), BorderThickness = new Thickness(1),
                Background = Surface(dark), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 8, 12, 8), MaxWidth = 230,
                Child = new TextBlock
                {
                    Text = nodes[i], TextWrapping = TextWrapping.Wrap,
                    Foreground = Ink(dark), FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            });
        }
        result = new ScrollViewer
        {
            Content = flow, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        return true;
    }

    public static bool TryBuildChart(string source, bool dark, out UIElement result)
    {
        result = null!;
        if (source.Length > 1500) return false;
        var entries = new List<(string label, double value)>();
        foreach (var line in source.Replace("\r", "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(',', 2);
            if (parts.Length != 2 || parts[0].Length > 36 || parts[0].Length == 0 ||
                !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                !double.IsFinite(number) || number < 0 || number > 1000000)
                return false;
            entries.Add((parts[0], number));
        }
        if (entries.Count == 0 || entries.Count > 12) return false;
        var max = Math.Max(1, entries.Max(x => x.value));
        var stack = new StackPanel { Spacing = 7, Padding = new Thickness(6) };
        foreach (var entry in entries)
        {
            var line = new StackPanel { Spacing = 3 };
            line.Children.Add(new TextBlock
            {
                Text = entry.label + "  " + entry.value.ToString("0.##", CultureInfo.InvariantCulture),
                Foreground = Ink(dark), FontSize = 12, TextWrapping = TextWrapping.Wrap
            });
            line.Children.Add(new Border
            {
                Width = Math.Max(2, entry.value / max * 220), Height = 13,
                Background = new SolidColorBrush(dark
                    ? Color.FromArgb(255, 106, 174, 224)
                    : Color.FromArgb(255, 88, 137, 190)),
                CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left
            });
            stack.Children.Add(line);
        }
        result = new Border
        {
            Child = stack, BorderBrush = Outline(dark), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7), Padding = new Thickness(5)
        };
        return true;
    }
}
