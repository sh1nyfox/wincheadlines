using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;

namespace TrayHeadlines;

internal sealed record FeedItem(string Title, string Url, DateTimeOffset? PublishedDate);

internal sealed class FeedService
{
    public const string FeedUrl = "https://www.windowscentral.com/feeds.xml";

    private const int MaxItems = 10;
    private const string UserAgentValue = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    private const string AcceptHeaderValue = "application/rss+xml, application/xml, */*";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private static readonly (string Suffix, string Offset)[] Rfc822TimeZones =
    [
        (" UT", " +0000"),
        (" UTC", " +0000"),
        (" GMT", " +0000"),
        (" EST", " -0500"),
        (" EDT", " -0400"),
        (" CST", " -0600"),
        (" CDT", " -0500"),
        (" MST", " -0700"),
        (" MDT", " -0600"),
        (" PST", " -0800"),
        (" PDT", " -0700")
    ];

    public async Task<List<FeedItem>> FetchAsync(string feedUrl = FeedUrl, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, feedUrl);
            request.Headers.UserAgent.ParseAdd(UserAgentValue);
            request.Headers.TryAddWithoutValidation("Accept", AcceptHeaderValue);

            using HttpResponseMessage response = await SharedHttpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            Log($"[FeedService] HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) fetching {feedUrl}");

            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            string xmlContent = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);

            List<FeedItem> items = Parse(xmlContent);
            Log($"[FeedService] Parsed {items.Count} item(s) from {feedUrl}");
            return items;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            Log($"[FeedService] Request timed out fetching {feedUrl}: {ex.Message}");
            return [];
        }
        catch (OperationCanceledException ex)
        {
            Log($"[FeedService] Request canceled fetching {feedUrl}: {ex.Message}");
            return [];
        }
        catch (HttpRequestException ex)
        {
            Log($"[FeedService] Network error fetching {feedUrl}: {ex.Message}");
            return [];
        }
        catch (XmlException ex)
        {
            Log($"[FeedService] Failed to parse XML from {feedUrl}: {ex.Message}");
            return [];
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException)
        {
            Log($"[FeedService] Invalid feed URL '{feedUrl}': {ex.Message}");
            return [];
        }
        catch (Exception ex)
        {
            Log($"[FeedService] Unexpected error fetching {feedUrl}: {ex.Message}");
            return [];
        }
    }

    internal static List<FeedItem> Parse(string xmlContent)
    {
        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            return [];
        }

        string sanitizedXml = xmlContent.Trim().TrimStart('\uFEFF').Trim();
        XDocument document = XDocument.Parse(sanitizedXml, LoadOptions.None);
        XElement? root = document.Root;
        if (root is null)
        {
            return [];
        }

        IEnumerable<FeedItem> items = root.Name.LocalName.Equals("feed", StringComparison.OrdinalIgnoreCase)
            ? ParseAtom(root)
            : ParseRss(root);

        return items
            .OrderByDescending(item => item.PublishedDate ?? DateTimeOffset.MinValue)
            .Take(MaxItems)
            .ToList();
    }

    private static IEnumerable<FeedItem> ParseRss(XElement root)
    {
        XElement? channel = root.Elements()
            .FirstOrDefault(e => e.Name.LocalName.Equals("channel", StringComparison.OrdinalIgnoreCase));

        IEnumerable<XElement> itemElements = channel is not null
            ? channel.Elements().Where(e => e.Name.LocalName.Equals("item", StringComparison.OrdinalIgnoreCase))
            : root.Descendants().Where(e => e.Name.LocalName.Equals("item", StringComparison.OrdinalIgnoreCase));

        foreach (XElement item in itemElements)
        {
            string title = NormalizeWhitespace(ReadElementText(FindChild(item, "title")));
            string url = ReadLinkValue(FindChild(item, "link"));
            string rawDate = NormalizeWhitespace(ReadElementText(FindChild(item, "pubDate")));
            if (string.IsNullOrEmpty(rawDate))
            {
                rawDate = NormalizeWhitespace(ReadElementText(FindChild(item, "date")));
            }

            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(url))
            {
                continue;
            }

            yield return new FeedItem(
                string.IsNullOrEmpty(title) ? "(Untitled)" : title,
                url,
                TryParseDate(rawDate));
        }
    }

    private static IEnumerable<FeedItem> ParseAtom(XElement root)
    {
        XNamespace ns = root.Name.Namespace;

        foreach (XElement entry in root.Elements(ns + "entry"))
        {
            string title = NormalizeWhitespace(ReadElementText(entry.Element(ns + "title")));

            string url = entry.Elements(ns + "link")
                .OrderBy(link =>
                {
                    string? rel = link.Attribute("rel")?.Value;
                    if (string.Equals(rel, "alternate", StringComparison.OrdinalIgnoreCase))
                    {
                        return 0;
                    }

                    return string.IsNullOrEmpty(rel) ? 1 : 2;
                })
                .Select(link => link.Attribute("href")?.Value.Trim())
                .FirstOrDefault(href => !string.IsNullOrEmpty(href))
                ?? string.Empty;

            string rawDate = NormalizeWhitespace(ReadElementText(entry.Element(ns + "published")));
            if (string.IsNullOrEmpty(rawDate))
            {
                rawDate = NormalizeWhitespace(ReadElementText(entry.Element(ns + "updated")));
            }

            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(url))
            {
                continue;
            }

            yield return new FeedItem(
                string.IsNullOrEmpty(title) ? "(Untitled)" : title,
                url,
                TryParseDate(rawDate));
        }
    }

    private static XElement? FindChild(XElement parent, string localName)
    {
        return parent.Elements()
            .FirstOrDefault(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadElementText(XElement? element)
    {
        return element is null ? string.Empty : element.Value.Trim();
    }

    private static string ReadLinkValue(XElement? linkElement)
    {
        if (linkElement is null)
        {
            return string.Empty;
        }

        string text = ReadElementText(linkElement);
        if (!string.IsNullOrEmpty(text))
        {
            return text;
        }

        return linkElement.Attribute("href")?.Value.Trim() ?? string.Empty;
    }

    private static string NormalizeWhitespace(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static DateTimeOffset? TryParseDate(string rawDate)
    {
        if (string.IsNullOrWhiteSpace(rawDate))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(
                rawDate,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsed))
        {
            return parsed;
        }

        foreach ((string suffix, string offset) in Rfc822TimeZones)
        {
            if (rawDate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                string normalized = rawDate[..^suffix.Length] + offset;
                if (DateTimeOffset.TryParse(
                        normalized,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
                        out parsed))
                {
                    return parsed;
                }

                break;
            }
        }

        return null;
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };

        var client = new HttpClient(handler)
        {
            Timeout = RequestTimeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentValue);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", AcceptHeaderValue);
        return client;
    }

    private static void Log(string message)
    {
        Debug.WriteLine(message);
    }
}
