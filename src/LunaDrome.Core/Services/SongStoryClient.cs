using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LunaDrome.Core.Services;

/// <summary>What the Story tab shows about a song: the Wikipedia intro (about the song, else its
/// album, else the artist), the credits from MusicBrainz, and recordings connected to it.</summary>
public class SongStory
{
    /// <summary>"song", "album" or "artist": what <see cref="Paragraphs"/> is about; null = no article.</summary>
    public string? AboutKind { get; set; }
    public string? AboutTitle { get; set; }
    public List<string> Paragraphs { get; set; } = new();
    public string? WikipediaUrl { get; set; }
    public List<StoryCredit> Credits { get; set; } = new();
    public List<StoryLink> Related { get; set; } = new();
    public string? MusicBrainzUrl { get; set; }
    public DateTime FetchedAt { get; set; }

    public bool IsEmpty => Paragraphs.Count == 0 && Credits.Count == 0 && Related.Count == 0;
}

public record StoryCredit(string Role, string Names);

/// <summary>A recording connected to the song: Kind is "Samples", "Sampled by" or "Remix".</summary>
public record StoryLink(string Kind, string Title, string Artist);

/// <summary>
/// Looks up the story behind a song, like liner notes. MusicBrainz finds the recording (by title,
/// artist, album and length - a search lists live versions and remixes first, so it's ranked
/// here), its credits and connections; its work (the composition) has the writers and a Wikidata
/// link, which gives the exact Wikipedia article. Without one, Wikipedia is searched for the song,
/// then the album, then the artist's article is used. MusicBrainz allows one request a second;
/// results are kept on disk for 30 days (a month-old "nothing found" is asked again after a week).
/// </summary>
public static partial class SongStoryClient
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim MusicBrainzGate = new(1);
    private static DateTime s_lastMusicBrainz = DateTime.MinValue;
    private static readonly Dictionary<string, SongStory> s_memory = new();
    private static readonly JsonSerializerOptions CacheJson = new() { WriteIndented = false };

    private static string CacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LunaDrome-Uno", "stories");

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        // MusicBrainz and Wikipedia both ask clients to say who they are.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LunaDrome/4 (https://github.com/Lun-Astra/LunaDrome)");
        return http;
    }

    private static readonly Dictionary<string, Task<SongStory>> s_pending = new();

    /// <summary>The story; a second call for the same song while it's being looked up (the next
    /// song's prefetch, then skipping to it) waits for that lookup instead of starting another.</summary>
    public static Task<SongStory> GetStoryAsync(string artist, string title, string album, int durationSeconds)
    {
        var key = Key(artist, title);
        lock (s_memory)
        {
            if (s_memory.TryGetValue(key, out var known))
                return Task.FromResult(known);
            if (s_pending.TryGetValue(key, out var running))
                return running;
            var task = FetchAsync(key, artist, title, album, durationSeconds);
            s_pending[key] = task;
            _ = task.ContinueWith(_ =>
            {
                lock (s_memory)
                    s_pending.Remove(key);
            }, TaskScheduler.Default);
            return task;
        }
    }

    private static async Task<SongStory> FetchAsync(string key, string artist, string title, string album, int durationSeconds)
    {
        var cancellationToken = CancellationToken.None;
        if (ReadCache(key) is { } cached)
        {
            lock (s_memory)
                s_memory[key] = cached;
            return cached;
        }

        var busy = new StrongBox<bool>();
        var story = await LookupAsync(artist, CleanTitle(title), CleanAlbum(album), durationSeconds, busy, cancellationToken);
        story.FetchedAt = DateTime.UtcNow;
        // MusicBrainz too busy for part of it: show what there is, but ask again next time.
        if (busy.Value)
            return story;
        lock (s_memory)
            s_memory[key] = story;
        WriteCache(key, story);
        return story;
    }

    private static async Task<SongStory> LookupAsync(string artist, string title, string album, int durationSeconds,
        StrongBox<bool> busy, CancellationToken ct)
    {
        var story = new SongStory();
        string? wikidata = null;
        string? artistWikidataSource = null;   // MusicBrainz artist id, for the artist fallback

        var recordingId = await FindRecordingAsync(artist, title, album, durationSeconds, busy, ct);
        if (recordingId != null)
        {
            story.MusicBrainzUrl = $"https://musicbrainz.org/recording/{recordingId}";
            using var recording = await MusicBrainzAsync(
                $"recording/{recordingId}?inc=artist-rels+place-rels+work-rels+recording-rels+artist-credits", busy, ct);
            if (recording != null)
            {
                var root = recording.RootElement;
                artistWikidataSource = FirstArtistId(root);
                var (credits, related, workId) = ReadRecording(root);
                if (workId != null)
                {
                    using var work = await MusicBrainzAsync($"work/{workId}?inc=artist-rels+url-rels", busy, ct);
                    if (work != null)
                    {
                        var writers = Names(work.RootElement, "writer", "composer", "lyricist");
                        if (writers.Count > 0)
                            credits.Insert(0, new StoryCredit("Written by", Join(writers)));
                        wikidata = WikidataId(work.RootElement);
                    }
                }
                story.Credits = credits;
                story.Related = related;
            }
        }

        // The article: about the song (exact via Wikidata, else a careful search), else the album, else the artist.
        var article = wikidata != null ? await EnglishTitleAsync(wikidata, ct) : null;
        var kind = "song";
        article ??= await SearchWikipediaAsync($"\"{title}\" {artist} song", title, artist, ct);
        if (article == null && album.Length > 0)
        {
            kind = "album";
            article = await SearchWikipediaAsync($"\"{album}\" {artist} album", album, artist, ct);
        }
        if (article == null && artistWikidataSource != null)
        {
            kind = "artist";
            using var artistDoc = await MusicBrainzAsync($"artist/{artistWikidataSource}?inc=url-rels", busy, ct);
            if (artistDoc != null && WikidataId(artistDoc.RootElement) is { } artistWikidata)
                article = await EnglishTitleAsync(artistWikidata, ct);
        }
        if (article != null)
        {
            var paragraphs = await IntroAsync(article, ct);
            if (paragraphs.Count > 0)
            {
                story.AboutKind = kind;
                story.AboutTitle = ShownTitle(article);
                story.Paragraphs = paragraphs;
                story.WikipediaUrl = "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(article.Replace(' ', '_'));
            }
        }
        return story;
    }

    // ---- the highlight ----

    // Phrases that mark the kind of fact liner notes lead with: how a song came about, what
    // almost happened, what it's built on, how big it got.
    private static readonly (string Phrase, int Weight)[] StoryPhrases =
    [
        ("initially", 3), ("originally", 3), ("did not want", 4), ("didn't want", 4), ("disliked", 3), ("almost", 3),
        ("nearly", 2), ("inspired by", 3), ("inspiration", 3), ("written about", 3), ("wrote the song", 3), ("named after", 3),
        ("dedicated to", 3), ("in memory of", 3), ("tribute to", 2), ("banned", 3), ("improvised", 3), ("one take", 3),
        ("first take", 3), ("rejected", 2), ("refused", 2), ("accident", 2), ("samples", 2), ("sampled", 2), ("cover of", 2),
        ("billion", 2), ("number one", 2), ("number two", 1), ("grammy", 2), ("signature song", 2), ("highest", 1),
        ("written in", 2), ("recorded in", 1), ("only song", 2), ("last song", 2), ("first song", 2),
        ("topped", 2), ("best-selling", 2), ("most expensive", 3), ("interpolat", 2), ("wrote", 2), ("about his", 2),
        ("about her", 2), ("about their", 2), ("story", 1), ("legend", 1), ("controvers", 2), ("lawsuit", 2),
    ];

    /// <summary>The most story-like sentence of the intro ("Bennington said he initially disliked
    /// the song…"), shown as "Did you know?" - null when nothing stands out. Never the opening
    /// sentence, which only says what the song is.</summary>
    public static string? PickHighlight(IReadOnlyList<string> paragraphs)
    {
        string? best = null;
        var bestScore = 2;
        var first = true;
        foreach (var paragraph in paragraphs)
            foreach (var sentence in Sentences().Split(paragraph))
            {
                if (first)
                {
                    first = false;
                    continue;
                }
                var lower = sentence.ToLowerInvariant();
                var score = StoryPhrases.Where(p => lower.Contains(p.Phrase)).Sum(p => p.Weight);
                if (score > bestScore && sentence.Length is > 40 and < 320)
                {
                    best = sentence.Trim();
                    bestScore = score;
                }
            }
        return best;
    }

    // A sentence ends at ". " / "! " / "? " after a lowercase letter, digit or bracket and before a
    // capital or a quote - so "the U.S. Billboard Hot 100" stays one sentence.
    [GeneratedRegex(@"(?<=[a-z0-9)\]][.!?][""”]?)\s+(?=[A-Z""“])")]
    private static partial Regex Sentences();

    // ---- MusicBrainz ----

    /// <summary>Null when it isn't there; MusicBrainz answering "busy" (503, often, even at one
    /// request a second) is tried 5 times with growing pauses, then sets <paramref name="busy"/>.</summary>
    private static async Task<JsonDocument?> MusicBrainzAsync(string path, StrongBox<bool> busy, CancellationToken ct)
    {
        var url = $"https://musicbrainz.org/ws/2/{path}{(path.Contains('?') ? '&' : '?')}fmt=json";
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await MusicBrainzGate.WaitAsync(ct);
            try
            {
                var wait = s_lastMusicBrainz.AddMilliseconds(1100) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct);
                s_lastMusicBrainz = DateTime.UtcNow;
                using var response = await Http.GetAsync(url, ct);
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable || response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    s_lastMusicBrainz = DateTime.UtcNow.AddSeconds(attempt);   // busy: back off more each time
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    return null;
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            }
            finally
            {
                MusicBrainzGate.Release();
            }
        }
        busy.Value = true;
        return null;
    }

    /// <summary>The studio recording: the search ranks live versions, remixes and the music video
    /// as high as the song, so only exact titles without a qualifier ("live, 2008…", "demo")
    /// and about the right length count, and the one on the most releases wins.</summary>
    private static async Task<string?> FindRecordingAsync(string artist, string title, string album, int durationSeconds,
        StrongBox<bool> busy, CancellationToken ct)
    {
        var queries = new List<string>();
        var basic = $"recording:\"{Lucene(title)}\" AND artist:\"{Lucene(artist)}\" AND video:false";
        if (album.Length > 0)
            queries.Add($"{basic} AND release:\"{Lucene(album)}\"");
        queries.Add(basic);

        foreach (var query in queries)
        {
            using var doc = await MusicBrainzAsync($"recording?query={Uri.EscapeDataString(query)}&limit=25", busy, ct);
            if (doc == null || !doc.RootElement.TryGetProperty("recordings", out var recordings))
                continue;
            string? best = null;
            var bestReleases = -1;
            foreach (var r in recordings.EnumerateArray())
            {
                if (Normalize(Str(r, "title")) != Normalize(title) || Str(r, "disambiguation").Length > 0)
                    continue;
                if (durationSeconds > 0 && r.TryGetProperty("length", out var length) && length.ValueKind == JsonValueKind.Number
                    && Math.Abs(length.GetInt32() / 1000.0 - durationSeconds) > 10)
                    continue;
                var releases = r.TryGetProperty("releases", out var rel) ? rel.GetArrayLength() : 0;
                if (releases > bestReleases)
                {
                    best = Str(r, "id");
                    bestReleases = releases;
                }
            }
            if (best != null)
                return best;
        }
        return null;
    }

    private static (List<StoryCredit> Credits, List<StoryLink> Related, string? WorkId) ReadRecording(JsonElement root)
    {
        var credits = new List<StoryCredit>();
        void Add(string role, List<string> names)
        {
            if (names.Count > 0)
                credits.Add(new StoryCredit(role, Join(names)));
        }
        Add("Produced by", Names(root, "producer"));
        Add("Mixed by", Names(root, "mix"));
        Add("Vocals", Names(root, "vocal"));

        var places = new List<string>();
        string? workId = null;
        var samples = new List<StoryLink>();
        var remixes = new List<StoryLink>();
        var sampledBy = new List<StoryLink>();
        if (root.TryGetProperty("relations", out var relations))
            foreach (var r in relations.EnumerateArray())
            {
                var type = Str(r, "type");
                var forward = Str(r, "direction") == "forward";
                if (type == "recorded at" && r.TryGetProperty("place", out var place))
                {
                    var area = place.TryGetProperty("area", out var a) && a.ValueKind == JsonValueKind.Object ? Str(a, "name") : "";
                    var name = Str(place, "name") + (area.Length > 0 ? $", {area}" : "");
                    if (!places.Contains(name))
                        places.Add(name);
                }
                else if (type == "performance" && workId == null && r.TryGetProperty("work", out var work))
                    workId = Str(work, "id");
                else if (r.TryGetProperty("recording", out var other) && other.ValueKind == JsonValueKind.Object)
                {
                    var link = new StoryLink("", Str(other, "title"), CreditName(other));
                    if (link.Title.Length == 0)
                        continue;
                    // "samples material": forward = this song samples the other one.
                    if (type == "samples material")
                        (forward ? samples : sampledBy).Add(link with { Kind = forward ? "Samples" : "Sampled by" });
                    else if (type == "remix" && !forward)
                        remixes.Add(link with { Kind = "Remix" });
                }
            }
        Add("Recorded at", places);
        if (Str(root, "first-release-date") is { Length: >= 4 } date)
            credits.Add(new StoryCredit("First released", FormatDate(date)));

        // What it samples matters most, then remixes, then the (often many, often obscure) songs sampling it.
        var related = samples.Concat(remixes.OrderBy(l => l.Title.Length)).Concat(sampledBy).Take(4).ToList();
        return (credits, related, workId);
    }

    private static List<string> Names(JsonElement root, params string[] types)
    {
        var names = new List<string>();
        if (root.TryGetProperty("relations", out var relations))
            foreach (var r in relations.EnumerateArray())
                if (types.Contains(Str(r, "type")) && r.TryGetProperty("artist", out var artist))
                {
                    // The name they're known by: the credit can be a legal name ("Bradford Phillip Delson").
                    var name = Str(artist, "name") is { Length: > 0 } known ? known : Str(r, "target-credit");
                    if (name.Length > 0 && !names.Contains(name))
                        names.Add(name);
                }
        return names;
    }

    private static string CreditName(JsonElement recording)
    {
        if (!recording.TryGetProperty("artist-credit", out var credit) || credit.ValueKind != JsonValueKind.Array)
            return "";
        var sb = new StringBuilder();
        foreach (var c in credit.EnumerateArray())
            sb.Append(Str(c, "name")).Append(Str(c, "joinphrase"));
        return sb.ToString();
    }

    private static string? FirstArtistId(JsonElement recording) =>
        recording.TryGetProperty("artist-credit", out var credit) && credit.ValueKind == JsonValueKind.Array
        && credit.GetArrayLength() > 0 && credit[0].TryGetProperty("artist", out var artist)
            ? Str(artist, "id") : null;

    private static string? WikidataId(JsonElement root)
    {
        if (root.TryGetProperty("relations", out var relations))
            foreach (var r in relations.EnumerateArray())
                if (Str(r, "type") == "wikidata" && r.TryGetProperty("url", out var url)
                    && Str(url, "resource") is { Length: > 0 } resource)
                    return resource[(resource.LastIndexOf('/') + 1)..];
        return null;
    }

    // ---- Wikipedia ----

    private static async Task<string?> EnglishTitleAsync(string wikidataId, CancellationToken ct)
    {
        var json = await GetStringOrNullAsync(
            $"https://www.wikidata.org/w/api.php?action=wbgetentities&ids={wikidataId}&props=sitelinks&sitefilter=enwiki&format=json", ct);
        if (json == null)
            return null;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("entities", out var entities)
               && entities.TryGetProperty(wikidataId, out var entity)
               && entity.TryGetProperty("sitelinks", out var links)
               && links.TryGetProperty("enwiki", out var enwiki)
            ? Str(enwiki, "title") : null;
    }

    /// <summary>An article whose title starts with <paramref name="name"/> and whose snippet names
    /// the artist - so "Hurt" finds the Nine Inch Nails song, not the emotion.</summary>
    private static async Task<string?> SearchWikipediaAsync(string query, string name, string artist, CancellationToken ct)
    {
        var json = await GetStringOrNullAsync(
            $"https://en.wikipedia.org/w/api.php?action=query&list=search&srlimit=5&format=json&srsearch={Uri.EscapeDataString(query)}", ct);
        if (json == null)
            return null;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("search", out var results))
            return null;
        var artistKey = Normalize(artist);
        foreach (var r in results.EnumerateArray())
        {
            var title = Str(r, "title");
            var snippet = Normalize(Regex.Replace(Str(r, "snippet"), "<[^>]+>", ""));
            if (Normalize(title).StartsWith(Normalize(name)) && artistKey.Length > 0 && snippet.Contains(artistKey))
                return title;
        }
        return null;
    }

    private const int IntroMax = 2000;

    /// <summary>The article's introduction, as paragraphs: up to about 2000 characters, the last
    /// one cut after a whole sentence (the good bits are often in the third paragraph).</summary>
    private static async Task<List<string>> IntroAsync(string article, CancellationToken ct)
    {
        var json = await GetStringOrNullAsync(
            "https://en.wikipedia.org/w/api.php?action=query&prop=extracts&exintro=1&explaintext=1&redirects=1&format=json&titles="
            + Uri.EscapeDataString(article), ct);
        var paragraphs = new List<string>();
        if (json == null)
            return paragraphs;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages))
            return paragraphs;
        foreach (var page in pages.EnumerateObject())
        {
            var left = IntroMax;
            foreach (var p in Str(page.Value, "extract").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (p.Length <= left)
                {
                    paragraphs.Add(p);
                    left -= p.Length;
                    continue;
                }
                var cut = p.LastIndexOf(". ", left, StringComparison.Ordinal);
                if (cut > 120)
                    paragraphs.Add(p[..(cut + 1)]);
                break;
            }
        }
        return paragraphs;
    }

    [GeneratedRegex(@"\s+\([^)]*\b(song|album|EP|single|band|singer|musician|rapper|group|soundtrack|composer|DJ|producer)\)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex ArticleQualifier();

    /// <summary>"Noita (album)" / "Stronger (Kanye West song)" → the name as it's shown.</summary>
    private static string ShownTitle(string article) => ArticleQualifier().Replace(article, "");

    private static async Task<string?> GetStringOrNullAsync(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
    }

    // ---- cache ----

    private static string Key(string artist, string title) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Normalize(artist)}|{Normalize(title)}")))[..24];

    private static SongStory? ReadCache(string key)
    {
        try
        {
            var path = Path.Combine(CacheDir, key + ".json");
            if (!File.Exists(path))
                return null;
            var story = JsonSerializer.Deserialize<SongStory>(File.ReadAllText(path));
            var age = DateTime.UtcNow - (story?.FetchedAt ?? DateTime.MinValue);
            return story == null || age > TimeSpan.FromDays(30) || (story.IsEmpty && age > TimeSpan.FromDays(7)) ? null : story;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteCache(string key, SongStory story)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllText(Path.Combine(CacheDir, key + ".json"), JsonSerializer.Serialize(story, CacheJson));
        }
        catch
        {
            // only a cache
        }
    }

    // ---- text helpers ----

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string Join(List<string> names) =>
        names.Count <= 4 ? string.Join(", ", names) : string.Join(", ", names.Take(3)) + $" +{names.Count - 3}";

    private static string FormatDate(string date) =>
        DateTime.TryParseExact(date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) ? d.ToString("d MMMM yyyy")
        : DateTime.TryParseExact(date, "yyyy-MM", null, System.Globalization.DateTimeStyles.None, out d) ? d.ToString("MMMM yyyy")
        : date[..4];

    private static string Lucene(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>Lowercase letters and digits only, so “In the End” = "In The End" = "in the end".</summary>
    private static string Normalize(string s) =>
        new(s.ToLowerInvariant().Replace('’', '\'').Where(char.IsLetterOrDigit).ToArray());

    [GeneratedRegex(@"\s*[\(\[](feat\.?|ft\.?|with|from|official|remaster(ed)?|\d{4} remaster)[^\)\]]*[\)\]]|\s+-\s+(\d{4}\s+)?remaster(ed)?.*$|\s+-\s+.*version$",
        RegexOptions.IgnoreCase)]
    private static partial Regex TitleNoise();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*(edition|remaster|deluxe|version|anniversary|expanded)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex AlbumNoise();

    /// <summary>"In the End - Remastered 2020" / "Song (feat. X)" → the plain title.</summary>
    public static string CleanTitle(string title) => TitleNoise().Replace(title, "").Trim();

    /// <summary>"Hybrid Theory (Bonus Edition)" → "Hybrid Theory".</summary>
    public static string CleanAlbum(string album) => AlbumNoise().Replace(album ?? "", "").Trim();
}
