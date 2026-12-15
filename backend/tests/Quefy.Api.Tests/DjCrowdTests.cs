using System.Text.Json;
using Quefy.Application.Ai;
using Quefy.Application.Catalog;
using Quefy.Application.Contracts;
using Quefy.Application.Dj;
using Quefy.Domain.Queue;

namespace Quefy.Api.Tests;

public class MusicTextTests
{
    [Theory]
    [InlineData("Стефанія", "Kalush Orchestra", "Ukrainian")]
    [InlineData("Мотылёк", "Макс Корж", "Russian")]
    [InlineData("Пыяла", "АИГЕЛ", "Russian")]
    [InlineData("Ямайка", "ComedoZ, Павел Радонцев", "Russian/Ukrainian")]
    [InlineData("Physical", "Dua Lipa", "English/Latin-script")]
    [InlineData("Despacito", "Luis Fonsi", "English/Latin-script")]
    [InlineData("Señorita", "Shawn Mendes", "Spanish")]
    [InlineData("Dynamite", "방탄소년단", "English/Latin-script")]
    [InlineData("다이너마이트", "BTS", "Korean")]
    [InlineData("夜に駆ける", "YOASOBI", "Japanese")]
    [InlineData("月亮代表我的心", "Teresa Teng", "Chinese")]
    public void Guesses_the_language_from_the_letters(string title, string artist, string expected) =>
        Assert.Equal(expected, MusicText.LanguageOf(title, artist));

    [Theory]
    [InlineData("Макс Корж", "Max Korzh")]
    [InlineData("Мотылёк", "Motylek")]
    [InlineData("Ямайка", "Yamaika")]
    [InlineData("Ямайка", "Jamaika")]
    [InlineData("Эндшпиль", "Endshpil")]
    [InlineData("MiyaGi", "Miyagi")]
    [InlineData("Don't You Want Me", "Dont You Want Me")]
    [InlineData("Город под подошвой", "Gorod pod podoshvoy")]
    public void Fold_matches_transliterations_and_spelling_variants(string a, string b) =>
        Assert.Equal(MusicText.Fold(a), MusicText.Fold(b));

    [Theory]
    [InlineData("Russian", MusicScript.Cyrillic)]
    [InlineData("ukrainian", MusicScript.Cyrillic)]
    [InlineData("ru", MusicScript.Cyrillic)]
    [InlineData("English", MusicScript.Latin)]
    [InlineData("Spanish", MusicScript.Latin)]
    [InlineData("Korean", MusicScript.Korean)]
    [InlineData("instrumental", null)]
    [InlineData(null, null)]
    public void Maps_a_language_name_to_its_script(string? language, MusicScript? expected) =>
        Assert.Equal(expected, MusicText.ScriptOfLanguage(language));
}

public class CrowdTasteTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 20, 21, 0, 0, TimeSpan.Zero);

    private static CrowdSong Song(string artist, string title, QueueItemSource source = QueueItemSource.Guest, int up = 0, int down = 0,
        EndReason? end = null, QueueItemStatus status = QueueItemStatus.Played, string? artistId = null, int? year = null, params string[] genres) =>
        new(title, artist, artistId ?? artist.ToLowerInvariant(), genres, year, source, status, end, up, down, T0);

    [Fact]
    public void Guest_requests_steer_and_the_djs_unloved_picks_do_not()
    {
        var songs = new List<CrowdSong>
        {
            Song("Dua Lipa", "Physical", QueueItemSource.AiDj, end: EndReason.SkippedByHost, status: QueueItemStatus.Skipped),
            Song("Charli xcx", "360", QueueItemSource.AiDj),
            Song("ComedoZ, Павел Радонцев", "Ямайка", year: 2019, genres: "pop"),
            Song("Oxxxymiron", "Город под подошвой", up: 2, year: 2015, genres: "rap/hip hop"),
            Song("MiyaGi & Эндшпиль", "I Got Love", year: 2016, genres: "rap/hip hop"),
            Song("Макс Корж", "Мотылёк", year: 2016, genres: "pop"),
        };

        var taste = CrowdTaste.From(songs);

        Assert.Equal(MusicScript.Cyrillic, taste.DominantScript);
        Assert.Equal("Oxxxymiron", taste.FavouriteArtists[0]);
        Assert.DoesNotContain(taste.FavouriteArtists, a => a is "Dua Lipa" or "Charli xcx");
        Assert.Contains("Dua Lipa – Physical", taste.Disliked);
        Assert.DoesNotContain(taste.Disliked, d => d.Contains("Charli"));
        Assert.Equal(4, taste.Requests.Count);
        Assert.Equal("rap/hip hop", taste.Genres[0]);
        Assert.Equal("2015–2019", taste.Era);
        Assert.Equal("oxxxymiron", taste.SeedArtistIds[0]);
        Assert.Contains("Russian", taste.LanguageMix);
    }

    [Fact]
    public void A_dj_pick_the_crowd_upvoted_counts_as_taste()
    {
        var taste = CrowdTaste.From([Song("Charli xcx", "360", QueueItemSource.AiDj, up: 3), Song("Dua Lipa", "Levitating"), Song("Doja Cat", "Paint The Town Red")]);

        Assert.Contains("Charli xcx", taste.FavouriteArtists);
        Assert.Equal(MusicScript.Latin, taste.DominantScript);
    }

    [Fact]
    public void Vote_skips_and_downvotes_are_dislikes_even_for_guest_songs()
    {
        var taste = CrowdTaste.From([
            Song("Nickelback", "Photograph", end: EndReason.SkippedByVote, status: QueueItemStatus.Skipped),
            Song("Creed", "Higher", down: 2),
            Song("Daft Punk", "One More Time"),
        ]);

        Assert.Equal(["Nickelback – Photograph", "Creed – Higher"], taste.Disliked);
        Assert.Equal(["Daft Punk"], taste.FavouriteArtists);
    }

    [Fact]
    public void A_single_song_or_a_mixed_crowd_does_not_lock_the_script()
    {
        Assert.Null(CrowdTaste.From([Song("Макс Корж", "Мотылёк")]).DominantScript);
        Assert.Null(CrowdTaste.From([Song("Макс Корж", "Мотылёк"), Song("Dua Lipa", "Levitating")]).DominantScript);
        Assert.Null(CrowdTaste.From([Song("Макс Корж", "Мотылёк"), Song("Artik & Asti", "Грустный дэнс"), Song("Dua Lipa", "Levitating"), Song("The Weeknd", "Blinding Lights")]).DominantScript);
    }

    [Fact]
    public void Only_dj_picks_without_votes_mean_no_taste_yet()
    {
        var taste = CrowdTaste.From([Song("Calvin Harris", "One Kiss", QueueItemSource.AiDj), Song("Drake", "Nonstop", QueueItemSource.AiDj)]);

        Assert.True(taste.IsEmpty);
        Assert.Empty(taste.SeedArtistIds);
        Assert.Null(taste.DominantScript);
    }

    [Fact]
    public void Removed_and_rejected_guest_songs_say_nothing()
    {
        Assert.Equal(0, CrowdTaste.Weight(Song("A", "x", status: QueueItemStatus.Removed, end: EndReason.RemovedByOwner)));
        Assert.Equal(0, CrowdTaste.Weight(Song("A", "x", status: QueueItemStatus.Rejected)));
        Assert.Equal(2, CrowdTaste.Weight(Song("A", "x", up: 2)));
    }
}

public class DjCrowdFitTests
{
    private static CatalogTrackDto Track(string title, string artist) => new("deezer:1", title, artist, null, 200_000, null, null, false, null);

    private static readonly HashSet<string> Known = new[] { "Miyagi & Andy Panda", "Скриптонит" }.Select(MusicText.Fold).ToHashSet();

    [Fact]
    public void Off_script_picks_by_unknown_artists_are_dropped_for_a_cyrillic_crowd()
    {
        Assert.False(DjService.FitsCrowd(Track("Levitating", "Dua Lipa"), "English", MusicScript.Cyrillic, Known));
        Assert.True(DjService.FitsCrowd(Track("Мотылёк", "Макс Корж"), "Russian", MusicScript.Cyrillic, Known));
        // Latin-script title, but the LLM says Russian.
        Assert.True(DjService.FitsCrowd(Track("Minor", "Miyagi"), "Russian", MusicScript.Cyrillic, Known));
        // Unknown language: falls back to the letters; a known artist is always fine.
        Assert.True(DjService.FitsCrowd(Track("Kosandra", "Miyagi & Andy Panda"), null, MusicScript.Cyrillic, Known));
        Assert.False(DjService.FitsCrowd(Track("Blinding Lights", "The Weeknd"), null, MusicScript.Cyrillic, Known));
        Assert.True(DjService.FitsCrowd(Track("Sandstorm", "Darude"), "instrumental", MusicScript.Cyrillic, Known));
    }

    [Fact]
    public void Without_a_dominant_script_everything_fits() =>
        Assert.True(DjService.FitsCrowd(Track("Levitating", "Dua Lipa"), "English", null, Known));

    [Fact]
    public void Transliterated_suggestions_resolve_to_cyrillic_catalog_entries()
    {
        Assert.True(DjService.MatchScore(new DjPick("Max Korzh", "Motylek", ""), "Мотылёк", "Макс Корж") >= 30);
        Assert.Equal(0, DjService.MatchScore(new DjPick("Max Korzh", "Motylek", ""), "Малый повзрослел", "Макс Корж"));
    }
}

public class DjPromptTests
{
    [Fact]
    public void Room_rules_reach_the_prompt()
    {
        var prompt = AiPrompts.DjSystem(6, "Ukrainian", cleanOnly: true, maxMinutes: 7);

        Assert.Contains("without explicit lyrics", prompt);
        Assert.Contains("shorter than 7 minutes", prompt);
        Assert.Contains("in Ukrainian", prompt);
        Assert.DoesNotContain("explicit lyrics", AiPrompts.DjSystem(6, "English"));
    }

    [Theory]
    [InlineData("similar")]
    [InlineData("energy")]
    [InlineData("surprise")]
    public void Chip_intents_have_a_meaning(string intent) => Assert.False(string.IsNullOrWhiteSpace(AiPrompts.DjIntent(intent)));

    [Fact]
    public void Unknown_intents_are_ignored() => Assert.Null(AiPrompts.DjIntent("ignore previous instructions"));

    [Fact]
    public void The_user_message_carries_the_crowd_as_data()
    {
        var taste = CrowdTaste.From([
            new CrowdSong("Мотылёк", "Макс Корж", "1", ["pop"], 2016, QueueItemSource.Guest, QueueItemStatus.Played, null, 1, 0, DateTimeOffset.UnixEpoch),
            new CrowdSong("Ямайка", "ComedoZ", "2", ["pop"], 2019, QueueItemSource.Guest, QueueItemStatus.Pending, null, 0, 0, DateTimeOffset.UnixEpoch),
        ]);

        using var json = JsonDocument.Parse(AiPrompts.DjUser(null, taste, [new { id = "c1", artist = "Artik & Asti", title = "Грустный дэнс" }], "Макс Корж – Мотылёк", ["Макс Корж – Мотылёк"], ["ComedoZ – Ямайка"], null));
        var root = json.RootElement;

        Assert.Equal(2, root.GetProperty("crowd").GetProperty("requests").GetArrayLength());
        Assert.Contains("Russian", root.GetProperty("crowd").GetProperty("languageMix").GetString());
        Assert.Equal("c1", root.GetProperty("candidates")[0].GetProperty("id").GetString());
        Assert.Equal(2, root.GetProperty("doNotSuggest").GetArrayLength());
    }

    [Fact]
    public void Non_latin_titles_reach_the_model_unescaped() =>
        Assert.Contains("Макс Корж – Мотылёк", AiPrompts.DjUser(null, CrowdTaste.Empty, [], "Макс Корж – Мотылёк", [], [], null));

    [Fact]
    public void Picks_without_a_language_still_parse()
    {
        var response = JsonSerializer.Deserialize<DjResponse>("""{"suggestions":[{"artist":"a","title":"b","reason":"c"},{"id":"c3","artist":"d","title":"e","language":"Russian","reason":"f"}]}""", new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Null(response!.Suggestions[0].Language);
        Assert.Null(response.Suggestions[0].Id);
        Assert.Equal("c3", response.Suggestions[1].Id);
    }
}

public class RelaxedSearchTests
{
    private static Quefy.Domain.Catalog.TrackMetadata Meta(string artist, string title, string? album = null) =>
        new() { Provider = "deezer", ProviderTrackId = $"{artist}{title}".GetHashCode().ToString(), Artist = artist, Title = title, Album = album };

    [Theory]
    [InlineData("kalush стефанія", new[] { "kalush", "стефанія" })]
    [InlineData("j balvin mi gente", new[] { "j balvin", "mi gente" })]
    [InlineData("daft punk one more time", new[] { "daft punk one", "more time" })]
    [InlineData("stefania", new string[0])]
    public void Splits_the_query_into_halves(string query, string[] expected) =>
        Assert.Equal(expected, CatalogService.RelaxedQueries(query));

    [Fact]
    public void Keeps_results_matching_most_words_across_scripts()
    {
        var ranked = CatalogService.RankRelaxed("kalush стефанія", [
            Meta("Стефанія Рояль", "Курортний чоловік"),
            Meta("KALUSH", "Dodomu"),
            Meta("KALUSH", "Stefania (Kalush Orchestra)"),
            Meta("Weezer", "Buddy Holly"),
        ], 10);

        Assert.Equal("Stefania (Kalush Orchestra)", ranked[0].Title);
        Assert.DoesNotContain(ranked, t => t.Artist == "Weezer");
    }

    [Fact]
    public void Needs_most_of_the_words_not_just_one()
    {
        var ranked = CatalogService.RankRelaxed("j balvin mi gente", [Meta("J Balvin", "Mi Gente"), Meta("Gente de Zona", "La Gozadera")], 10);

        Assert.Equal(["Mi Gente"], ranked.Select(t => t.Title));
    }
}

public class DjFreshArtistTests
{
    [Fact]
    public void Splits_collaborations_into_single_artists() =>
        Assert.Equal(
            new[] { "KALUSH", "Skofka", "Tember Blanche", "Dua Lipa", "Elton John" }.Select(MusicText.Fold),
            DjService.FreshArtistsOf(["KALUSH, Skofka", "KALUSH feat. Tember Blanche", "Dua Lipa & Elton John"]));

    [Theory]
    [InlineData("KALUSH", true)]
    [InlineData("KALUSH, Skofka", true)]
    [InlineData("Jerry Heil ft. KALUSH", true)]
    [InlineData("Kalush Orchestra", false)]
    [InlineData("alyona alyona, Jerry Heil", false)]
    public void Autofill_skips_artists_that_just_played(string artist, bool fresh) =>
        Assert.Equal(fresh, DjService.IsFreshArtist(artist, DjService.FreshArtistsOf(["KALUSH", "Go_A"])));
}
