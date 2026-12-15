using System.Text.Json;
using static Quefy.Api.Tests.Integration.FakeCatalog;

namespace Quefy.Api.Tests.Integration;

/// <summary>Queue, voting, Fair Play, idempotency, access and party end through the real HTTP pipeline and Postgres.</summary>
[Collection(ApiCollection.Name)]
public class RoomFlowTests(QuefyApiFactory api)
{
    private static List<JsonElement> Items(JsonElement queue) => queue.GetProperty("items").EnumerateArray().ToList();

    [DbFact]
    public async Task Fair_play_lets_every_guest_in_before_anyone_gets_a_second_song()
    {
        var host = await api.UserAsync("Host");
        var ann = await api.UserAsync("Ann");
        var bob = await api.UserAsync("Bob");
        var (roomId, code) = await host.CreateRoomAsync();
        await ann.JoinAsync(code);
        await bob.JoinAsync(code);

        var annFirst = await ann.AddAsync(roomId, Motylek);
        var annSecond = await ann.AddAsync(roomId, Polozhenie);
        var bobFirst = await bob.AddAsync(roomId, Sansara);

        var order = Items(await ann.GetAsync($"/rooms/{roomId}/queue")).Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([annFirst, bobFirst, annSecond], order);
    }

    [DbFact]
    public async Task Upvotes_count_once_per_person_and_can_be_cleared()
    {
        var host = await api.UserAsync("Host");
        var ann = await api.UserAsync("Ann");
        var (roomId, code) = await host.CreateRoomAsync();
        await ann.JoinAsync(code);
        var item = await host.AddAsync(roomId, Tantsy);

        await ann.SendAsync(HttpMethod.Put, $"/rooms/{roomId}/queue/{item}/vote", new { value = 1 });
        var (status, voted) = await ann.SendAsync(HttpMethod.Put, $"/rooms/{roomId}/queue/{item}/vote", new { value = 1 });
        Assert.Equal(200, status);
        Assert.Equal(1, voted.GetProperty("upvotes").GetInt32());
        Assert.Contains(ann.Id, voted.GetProperty("upvoterIds").EnumerateArray().Select(v => v.GetGuid()));

        var (_, cleared) = await ann.SendAsync(HttpMethod.Put, $"/rooms/{roomId}/queue/{item}/vote", new { value = 0 });
        Assert.Equal(0, cleared.GetProperty("upvotes").GetInt32());
    }

    [DbFact]
    public async Task A_queued_song_cannot_be_added_twice_and_the_conflict_points_to_it()
    {
        var host = await api.UserAsync("Host");
        var ann = await api.UserAsync("Ann");
        var (roomId, code) = await host.CreateRoomAsync();
        await ann.JoinAsync(code);
        var first = await host.AddAsync(roomId, Pulya);

        var (status, problem) = await ann.SendAsync(HttpMethod.Post, $"/rooms/{roomId}/queue", new { trackRef = Pulya.Ref });

        Assert.Equal(409, status);
        Assert.Equal("track_already_queued", problem.GetProperty("code").GetString());
        Assert.Equal(first, problem.GetProperty("queueItemId").GetGuid());
    }

    [DbFact]
    public async Task Retrying_an_add_with_the_same_idempotency_key_adds_it_once()
    {
        var host = await api.UserAsync("Host");
        var (roomId, _) = await host.CreateRoomAsync();
        var key = Guid.NewGuid().ToString();

        var (s1, a) = await host.SendAsync(HttpMethod.Post, $"/rooms/{roomId}/queue", new { trackRef = Shum.Ref }, key);
        var (s2, b) = await host.SendAsync(HttpMethod.Post, $"/rooms/{roomId}/queue", new { trackRef = Shum.Ref }, key);

        Assert.Equal(201, s1);
        Assert.Equal(201, s2);
        Assert.Equal(a.GetProperty("id").GetGuid(), b.GetProperty("id").GetGuid());
        Assert.Single(Items(await host.GetAsync($"/rooms/{roomId}/queue")));
    }

    [DbFact]
    public async Task Explicit_songs_are_refused_when_the_room_is_clean()
    {
        var host = await api.UserAsync("Host");
        var (roomId, _) = await host.CreateRoomAsync(allowExplicit: false);

        var (status, problem) = await host.SendAsync(HttpMethod.Post, $"/rooms/{roomId}/queue", new { trackRef = Vecherinka.Ref });

        Assert.Equal(422, status);
        Assert.Equal("explicit_not_allowed", problem.GetProperty("code").GetString());
    }

    [DbFact]
    public async Task Rooms_are_private_to_their_members()
    {
        var host = await api.UserAsync("Host");
        var stranger = await api.UserAsync("Stranger");
        var (roomId, _) = await host.CreateRoomAsync();

        var (status, problem) = await stranger.SendAsync(HttpMethod.Get, $"/rooms/{roomId}/queue");

        Assert.Equal(403, status);
        Assert.Equal("not_room_member", problem.GetProperty("code").GetString());
    }

    [DbFact]
    public async Task An_ended_party_refuses_songs_but_keeps_its_recap()
    {
        var host = await api.UserAsync("Host");
        var ann = await api.UserAsync("Ann");
        var (roomId, code) = await host.CreateRoomAsync("Last dance");
        await ann.JoinAsync(code);
        await ann.AddAsync(roomId, Stefania);

        await host.PostAsync($"/rooms/{roomId}/end", expected: 204);
        var (status, problem) = await ann.SendAsync(HttpMethod.Post, $"/rooms/{roomId}/queue", new { trackRef = Dodomu.Ref });
        var recap = await ann.GetAsync($"/rooms/{roomId}/recap");

        Assert.Equal(409, status);
        Assert.Equal("room_not_active", problem.GetProperty("code").GetString());
        Assert.Equal("Last dance", recap.GetProperty("name").GetString());
        Assert.False(recap.GetProperty("isActive").GetBoolean());
        Assert.Equal(2, recap.GetProperty("people").GetInt32());
    }

    [DbFact]
    public async Task Search_relaxes_queries_that_mix_scripts()
    {
        var host = await api.UserAsync("Host");

        var result = await host.GetAsync($"/catalog/search?q={Uri.EscapeDataString("kalush стефанія")}&limit=10");

        Assert.Equal(Stefania.Title, result.GetProperty("items")[0].GetProperty("title").GetString());
    }
}
