using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-49: Admins and Owners add bot members with a name and a role; each bot has its own client-credentials client
/// whose secret is shown once, stored as a hash, and can be rotated or revoked. A bot's token carries user, org and role
/// claims like a person's, so the same roles, workflow rules and RLS apply, and its work shows the bot as the actor.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BotEndpointsTests(TrekkyApiFactory factory)
{
    [Fact]
    public async Task An_admin_adds_a_bot_which_shows_as_a_bot_member_and_whose_secret_is_shown_once()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        using var admin = await InviteAndAcceptAsync(owner, "admin");

        var response = await SendAsync(admin, HttpMethod.Post, "/api/v1/bots", JsonContent.Create(new { displayName = "  Claude  " }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var created = (await response.Content.ReadFromJsonAsync<CreatedBotBody>())!;
        Assert.Equal(("Claude", null, "member", "bot"), (created.Member.User.DisplayName, created.Member.User.Email, created.Member.Role, created.Member.Kind));
        Assert.Equal($"bot-{created.Member.User.Id:N}", created.Credentials.ClientId);
        Assert.Equal(new BotBody(created.Credentials.ClientId, true), created.Member.Bot);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", created.Credentials.ClientSecret);

        var listed = (await MembersAsync(owner)).Single(m => m.User.Id == created.Member.User.Id);
        Assert.Equal(created.Member, listed);
        Assert.All((await MembersAsync(owner)).Where(m => m.Kind == "person"), m => Assert.Null(m.Bot));
    }

    [Fact]
    public async Task A_bots_token_carries_its_user_org_and_role_like_a_persons()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Claude", "viewer");

        var token = await TokenAsync(bot);

        var claims = AuthFlow.DecodeJwtPart(token, 1);
        var me = await MeAsync(owner);
        Assert.Equal(bot.UserId.ToString(), claims.GetProperty("sub").GetString());
        Assert.Equal(me.Organization.Id.ToString(), claims.GetProperty("org_id").GetString());
        Assert.Equal("viewer", claims.GetProperty("role").GetString());
        Assert.Equal("Claude", claims.GetProperty("name").GetString());
        Assert.False(claims.TryGetProperty("email", out _));

        using var request = AuthFlow.WithBearer(HttpMethod.Get, "/api/v1/me", token);
        var botMe = await (await Anonymous().SendAsync(request)).Content.ReadFromJsonAsync<MeBody>();
        Assert.Equal(("Claude", "viewer", me.Organization.Id), (botMe!.User.DisplayName, botMe.Role, botMe.Organization.Id));
    }

    [Fact]
    public async Task The_token_response_has_no_refresh_token_and_the_secret_is_stored_only_as_a_hash()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Hashed");

        var response = await RequestTokenAsync(bot.ClientId, bot.Secret);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bearer", body.GetProperty("token_type").GetString());
        Assert.InRange(body.GetProperty("expires_in").GetInt32(), 890, 900);
        Assert.False(body.TryGetProperty("refresh_token", out _));

        var stored = await ScalarAsync<string>(
            "SELECT client_secret FROM identity.openiddict_applications WHERE client_id = @client", ("client", bot.ClientId));
        Assert.False(string.IsNullOrEmpty(stored));
        Assert.DoesNotContain(bot.Secret, stored, StringComparison.Ordinal);
        Assert.Equal(0, await ScalarAsync<long>(
            "SELECT count(*) FROM identity.outbox WHERE envelope::text LIKE '%' || @secret || '%'", ("secret", bot.Secret)));
    }

    [Fact]
    public async Task A_bots_items_comments_and_history_show_the_bot_as_the_actor()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var project = await CreateProjectAsync(owner, "BOT");
        var bot = await CreateBotAsync(owner, "Claude");
        var token = await TokenAsync(bot);

        var item = await SendAsync(token, HttpMethod.Post, $"/api/v1/projects/{project}/work-items", JsonContent.Create(new { type = "task", title = "Made by a bot" }));
        Assert.Equal(HttpStatusCode.Created, item.StatusCode);
        var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var comment = await SendAsync(token, HttpMethod.Post, $"/api/v1/work-items/{itemId}/comments", JsonContent.Create(new { bodyMd = "Hello from the bot" }));
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);

        var detail = await GetAsync<JsonElement>(owner, $"/api/v1/work-items/{itemId}");
        Assert.Equal("Claude", detail.GetProperty("createdBy").GetProperty("displayName").GetString());
        var comments = await GetAsync<JsonElement>(owner, $"/api/v1/work-items/{itemId}/comments");
        Assert.Equal("Claude", comments.GetProperty("items")[0].GetProperty("author").GetProperty("displayName").GetString());
        var history = await WaitForHistoryAsync(owner, itemId);
        var created = history[^1].GetProperty("actor");
        Assert.Equal(("Claude", bot.UserId), (created.GetProperty("displayName").GetString(), created.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task A_bot_gets_the_same_422_for_a_disallowed_move_and_403_for_member_management_as_a_person_with_its_role()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var project = await CreateProjectAsync(owner, "SAME");
        using var person = await InviteAndAcceptAsync(owner, "member");
        var botToken = await TokenAsync(await CreateBotAsync(owner, "Claude", "member"));
        var target = (await MembersAsync(owner)).Single(m => m.User.Email == person.Email);

        foreach (var token in new[] { person.Tokens.AccessToken, botToken })
        {
            var item = await SendAsync(token, HttpMethod.Post, $"/api/v1/projects/{project}/work-items", JsonContent.Create(new { type = "task", title = "Workflow" }));
            Assert.Equal(HttpStatusCode.Created, item.StatusCode);
            var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            var move = AuthFlow.WithBearer(HttpMethod.Post, $"/api/v1/work-items/{itemId}/status", token);
            move.Content = JsonContent.Create(new { to = "done" });
            move.Headers.TryAddWithoutValidation("If-Match", item.Headers.ETag!.ToString());
            var refused = await Anonymous().SendAsync(move);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(["in_progress"], problem.GetProperty("allowedTransitions").EnumerateArray().Select(s => s.GetString()));

            await AssertProblemAsync(await SendAsync(token, HttpMethod.Post, "/api/v1/invites", JsonContent.Create(new { email = AuthFlow.NewEmail(), role = "viewer" })), HttpStatusCode.Forbidden);
            await AssertProblemAsync(await SendAsync(token, HttpMethod.Get, "/api/v1/invites"), HttpStatusCode.Forbidden);
            await AssertProblemAsync(await ChangeRoleAsync(token, target, "viewer"), HttpStatusCode.Forbidden);
            await AssertProblemAsync(await SendAsync(token, HttpMethod.Delete, $"/api/v1/members/{target.User.Id}"), HttpStatusCode.Forbidden);
            await AssertProblemAsync(await SendAsync(token, HttpMethod.Post, "/api/v1/bots", JsonContent.Create(new { displayName = "Another" })), HttpStatusCode.Forbidden);
            await AssertProblemAsync(await SendAsync(token, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = "Nope", key = "NOPE" })), HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task A_viewer_bot_reads_but_gets_403_for_writes_like_a_viewer()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var project = await CreateProjectAsync(owner, "VBOT");
        var token = await TokenAsync(await CreateBotAsync(owner, "Reader", "viewer"));

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, HttpMethod.Get, $"/api/v1/projects/{project}/work-items")).StatusCode);
        await AssertProblemAsync(
            await SendAsync(token, HttpMethod.Post, $"/api/v1/projects/{project}/work-items", JsonContent.Create(new { type = "task", title = "Nope" })),
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admins_add_member_and_viewer_bots_only_an_owner_adds_admin_bots_and_no_bot_is_an_owner()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        using var admin = await InviteAndAcceptAsync(owner, "admin");

        Assert.Equal(HttpStatusCode.Created, (await PostBotAsync(admin, "Viewer bot", "viewer")).StatusCode);
        await AssertProblemAsync(await PostBotAsync(admin, "Admin bot", "admin"), HttpStatusCode.Forbidden, "Only an Owner");
        var adminBot = await CreateBotAsync(owner, "Admin bot", "admin");

        var ownerBot = await PostBotAsync(owner, "Owner bot", "owner");
        await AssertProblemAsync(ownerBot, HttpStatusCode.BadRequest);
        Assert.True((await ownerBot.Content.ReadFromJsonAsync<ProblemBody>())?.Errors?.ContainsKey("role"));
        var promote = await ChangeRoleAsync(owner.Tokens.AccessToken, await BotMemberAsync(owner, adminBot), "owner");
        await AssertProblemAsync(promote, HttpStatusCode.UnprocessableEntity, "cannot be an Owner");

        // An Admin manages neither an Admin bot's secret nor its role; the Owner does.
        await AssertProblemAsync(await SendAsync(admin, HttpMethod.Post, $"/api/v1/bots/{adminBot.UserId}/secret"), HttpStatusCode.Forbidden, "Only an Owner");
        await AssertProblemAsync(await SendAsync(admin, HttpMethod.Delete, $"/api/v1/bots/{adminBot.UserId}/secret"), HttpStatusCode.Forbidden, "Only an Owner");
        await AssertProblemAsync(await ChangeRoleAsync(admin.Tokens.AccessToken, await BotMemberAsync(owner, adminBot), "member"), HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.OK, (await ChangeRoleAsync(owner.Tokens.AccessToken, await BotMemberAsync(owner, adminBot), "member")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin, HttpMethod.Post, $"/api/v1/bots/{adminBot.UserId}/secret")).StatusCode);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", "member")]
    [InlineData("Claude", "superuser")]
    public async Task A_bot_needs_a_name_and_a_known_role(string? displayName, string? role)
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);

        var response = await PostBotAsync(owner, displayName, role);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<ProblemBody>())?.Errors;
        Assert.True(errors?.ContainsKey(displayName is null || string.IsNullOrWhiteSpace(displayName) ? "displayName" : "role"));
        Assert.Single(await MembersAsync(owner));
    }

    [Fact]
    public async Task A_long_name_is_rejected()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);

        await AssertProblemAsync(await PostBotAsync(owner, new string('b', 81), null), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_new_secret_stops_the_old_one_and_the_bots_tokens()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Rotated");
        var oldToken = await TokenAsync(bot);

        var rotated = await SendAsync(owner, HttpMethod.Post, $"/api/v1/bots/{bot.UserId}/secret");

        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        Assert.Equal("no-store", rotated.Headers.CacheControl?.ToString());
        var issued = (await rotated.Content.ReadFromJsonAsync<CredentialsBody>())!;
        Assert.Equal(bot.ClientId, issued.ClientId);
        Assert.NotEqual(bot.Secret, issued.ClientSecret);
        await AssertTokenRefusedAsync(bot.ClientId, bot.Secret, "invalid_client");
        await AssertUnauthorizedAsync(oldToken);
        var newToken = await TokenAsync(bot with { Secret = issued.ClientSecret });
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(newToken, HttpMethod.Get, "/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task A_revoked_secret_ends_the_bots_tokens_until_a_new_secret_is_issued()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Revoked");
        var token = await TokenAsync(bot);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/bots/{bot.UserId}/secret")).StatusCode);

        await AssertTokenRefusedAsync(bot.ClientId, bot.Secret, "invalid_client");
        await AssertUnauthorizedAsync(token);
        var member = await BotMemberAsync(owner, bot);
        Assert.Equal(new BotBody(bot.ClientId, false), member.Bot);
        // Revoking again changes nothing.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/bots/{bot.UserId}/secret")).StatusCode);

        var issued = await (await SendAsync(owner, HttpMethod.Post, $"/api/v1/bots/{bot.UserId}/secret")).Content.ReadFromJsonAsync<CredentialsBody>();
        var again = await TokenAsync(bot with { Secret = issued!.ClientSecret });
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(again, HttpMethod.Get, "/api/v1/me")).StatusCode);
        Assert.True((await BotMemberAsync(owner, bot)).Bot!.HasSecret);
    }

    [Fact]
    public async Task After_a_role_change_the_bots_old_token_stops_and_its_next_token_has_the_new_role()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Demoted", "member");
        var oldToken = await TokenAsync(bot);

        Assert.Equal(HttpStatusCode.OK, (await ChangeRoleAsync(owner.Tokens.AccessToken, await BotMemberAsync(owner, bot), "viewer")).StatusCode);

        await AssertUnauthorizedAsync(oldToken);
        Assert.Equal("viewer", AuthFlow.DecodeJwtPart(await TokenAsync(bot), 1).GetProperty("role").GetString());
    }

    [Fact]
    public async Task A_removed_bot_gets_no_tokens_and_its_name_stays_on_its_work()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var project = await CreateProjectAsync(owner, "GONE");
        var bot = await CreateBotAsync(owner, "Retired bot");
        var token = await TokenAsync(bot);
        var item = await SendAsync(token, HttpMethod.Post, $"/api/v1/projects/{project}/work-items", JsonContent.Create(new { type = "task", title = "Left behind" }));
        var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/members/{bot.UserId}")).StatusCode);

        await AssertUnauthorizedAsync(token);
        await AssertTokenRefusedAsync(bot.ClientId, bot.Secret, "invalid_client");
        Assert.DoesNotContain(await MembersAsync(owner), m => m.User.Id == bot.UserId);
        await AssertProblemAsync(await SendAsync(owner, HttpMethod.Post, $"/api/v1/bots/{bot.UserId}/secret"), HttpStatusCode.NotFound);
        var detail = await GetAsync<JsonElement>(owner, $"/api/v1/work-items/{itemId}");
        Assert.Equal("Retired bot", detail.GetProperty("createdBy").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Bots_use_only_client_credentials_and_people_clients_cannot()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Strict");

        var refresh = await Anonymous().PostAsync(new Uri("/connect/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = bot.ClientId,
            ["client_secret"] = bot.Secret,
            ["refresh_token"] = owner.Tokens.RefreshToken,
        }));
        Assert.NotEqual(HttpStatusCode.OK, refresh.StatusCode);
        Assert.Contains((await refresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString(), new[] { "unauthorized_client", "invalid_grant" });

        var web = await Anonymous().PostAsync(new Uri("/connect/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = AuthFlow.ClientId,
        }));
        Assert.NotEqual(HttpStatusCode.OK, web.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RequestTokenAsync(bot.ClientId, bot.Secret)).StatusCode);
        await AssertTokenRefusedAsync(bot.ClientId, "wrong-secret-wrong-secret-wrong-secret-wro", "invalid_client");
    }

    [Fact]
    public async Task A_bot_logging_out_ends_its_token_but_keeps_its_secret()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Leaving");
        var token = await TokenAsync(bot);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(token, HttpMethod.Post, "/api/v1/auth/logout")).StatusCode);

        await AssertUnauthorizedAsync(token);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(await TokenAsync(bot), HttpMethod.Get, "/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Another_organizations_bot_cannot_be_managed_and_its_token_sees_only_its_own_organization()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory, "Acme");
        using var other = await AuthFlow.SignedUpUserAsync(factory, "Other");
        var project = await CreateProjectAsync(owner, "MINE");
        var bot = await CreateBotAsync(other, "Outsider");

        await AssertProblemAsync(await SendAsync(owner, HttpMethod.Post, $"/api/v1/bots/{bot.UserId}/secret"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await SendAsync(owner, HttpMethod.Delete, $"/api/v1/bots/{bot.UserId}/secret"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await SendAsync(owner, HttpMethod.Delete, $"/api/v1/members/{bot.UserId}"), HttpStatusCode.NotFound);

        var token = await TokenAsync(bot);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(token, HttpMethod.Get, $"/api/v1/projects/{project}")).StatusCode);
        var members = (await GetAsync<MemberListBody>(token, "/api/v1/members")).Items;
        Assert.Equal([("Outsider", "bot"), (other.Email, "person")], members.Select(m => (m.User.Email ?? m.User.DisplayName, m.Kind)).Order());
    }

    [Fact]
    public async Task Bot_changes_record_activity_events_without_the_secret()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Logged");
        var rotated = await (await SendAsync(owner, HttpMethod.Post, $"/api/v1/bots/{bot.UserId}/secret")).Content.ReadFromJsonAsync<CredentialsBody>();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/bots/{bot.UserId}/secret")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/members/{bot.UserId}")).StatusCode);

        var events = await EventsAsync(bot.UserId);

        Assert.Equal(
            ["BotCreated member bot", "BotSecretIssued true bot", "BotSecretRevoked  bot", "MemberRemoved member bot"],
            events.Select(e => e.Summary));
        var ownerId = (await MeAsync(owner)).User.Id;
        Assert.All(events, e => Assert.Equal(ownerId, e.ActorId));
        Assert.All(events, e => Assert.DoesNotContain(bot.Secret, e.Envelope, StringComparison.Ordinal));
        Assert.All(events, e => Assert.DoesNotContain(rotated!.ClientSecret, e.Envelope, StringComparison.Ordinal));
    }

    // Helpers

    /// <summary>A client without cookies, as a bot or a script calls the API: the same https://localhost issuer as browser clients.</summary>
    private HttpClient Anonymous() => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private async Task<SignedUpUser> InviteAndAcceptAsync(SignedUpUser owner, string role)
    {
        var email = AuthFlow.NewEmail();
        var created = await SendAsync(owner, HttpMethod.Post, "/api/v1/invites", JsonContent.Create(new { email, role }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var acceptUrl = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("acceptUrl").GetString()!;
        var client = factory.CreateBrowserClient();
        var accepted = await client.PostAsJsonAsync(
            new Uri("/api/v1/auth/invites/accept", UriKind.Relative),
            new { token = new Uri(acceptUrl).Fragment.TrimStart('#'), password = AuthFlow.Password, displayName = (string?)null });
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        return new SignedUpUser(client, email, AuthFlow.SessionCookie(accepted), await AuthFlow.GetTokensAsync(client));
    }

    private static Task<HttpResponseMessage> PostBotAsync(SignedUpUser actor, string? displayName, string? role)
        => SendAsync(actor, HttpMethod.Post, "/api/v1/bots", JsonContent.Create(new { displayName, role }));

    private static async Task<Bot> CreateBotAsync(SignedUpUser actor, string displayName, string? role = null)
    {
        var response = await PostBotAsync(actor, displayName, role);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedBotBody>())!;
        return new Bot(created.Member.User.Id, created.Credentials.ClientId, created.Credentials.ClientSecret);
    }

    private Task<HttpResponseMessage> RequestTokenAsync(string clientId, string clientSecret)
        => Anonymous().PostAsync(new Uri("/connect/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        }));

    private async Task<string> TokenAsync(Bot bot)
    {
        var response = await RequestTokenAsync(bot.ClientId, bot.Secret);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
    }

    private async Task AssertTokenRefusedAsync(string clientId, string clientSecret, string error)
    {
        var response = await RequestTokenAsync(clientId, clientSecret);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    private async Task AssertUnauthorizedAsync(string token)
        => Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(token, HttpMethod.Get, "/api/v1/me")).StatusCode);

    private static async Task<List<MemberBody>> MembersAsync(SignedUpUser user)
        => (await GetAsync<MemberListBody>(user, "/api/v1/members")).Items;

    private static async Task<MemberBody> BotMemberAsync(SignedUpUser reader, Bot bot)
        => (await MembersAsync(reader)).Single(m => m.User.Id == bot.UserId);

    private Task<HttpResponseMessage> ChangeRoleAsync(string token, MemberBody target, string role)
    {
        var request = AuthFlow.WithBearer(HttpMethod.Patch, $"/api/v1/members/{target.User.Id}", token);
        request.Content = JsonContent.Create(new { role });
        request.Headers.TryAddWithoutValidation("If-Match", target.Etag);
        return Anonymous().SendAsync(request);
    }

    private static Task<MeBody> MeAsync(SignedUpUser user) => GetAsync<MeBody>(user, "/api/v1/me");

    private static async Task<Guid> CreateProjectAsync(SignedUpUser user, string key)
    {
        var response = await SendAsync(user, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = $"Project {key}", key }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>The item's history, newest first, once its creation has arrived through the outbox.</summary>
    private static async Task<List<JsonElement>> WaitForHistoryAsync(SignedUpUser user, Guid itemId)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var page = await GetAsync<JsonElement>(user, $"/api/v1/work-items/{itemId}/history");
            var items = page.GetProperty("items").EnumerateArray().Select(e => e.Clone()).ToList();
            if (items.Count > 0)
            {
                return items;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"No history for {itemId} within 10 seconds.");
    }

    /// <summary>The member events in the identity outbox about <paramref name="userId"/>, oldest first.</summary>
    private async Task<List<(string Summary, Guid? ActorId, string Envelope)>> EventsAsync(Guid userId)
    {
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT event_type || ' ' || COALESCE(envelope->'payload'->>'role', envelope->'payload'->>'rotated', '') || ' ' || " +
            "(envelope->'payload'->>'kind'), (envelope->'actor'->>'id')::uuid, envelope::text " +
            "FROM identity.outbox WHERE envelope->'entity'->>'type' = 'member' AND envelope->'entity'->>'id' = @id ORDER BY id",
            connection);
        command.Parameters.AddWithValue("id", userId.ToString());
        var events = new List<(string, Guid?, string)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            events.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetGuid(1), reader.GetString(2)));
        }

        return events;
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? detailContains = null)
    {
        Assert.True(
            response.StatusCode == status,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} answered {response.StatusCode}, not {status}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        if (detailContains is not null)
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemBody>();
            Assert.Contains(detailContains, problem?.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<T> GetAsync<T>(SignedUpUser user, string path) => await GetAsync<T>(user.Tokens.AccessToken, path, user.Client);

    private async Task<T> GetAsync<T>(string token, string path) => await GetAsync<T>(token, path, Anonymous());

    private static async Task<T> GetAsync<T>(string token, string path, HttpClient client)
    {
        using var request = AuthFlow.WithBearer(HttpMethod.Get, path, token);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<HttpResponseMessage> SendAsync(SignedUpUser user, HttpMethod method, string path, HttpContent? content = null)
    {
        var request = AuthFlow.WithBearer(method, path, user.Tokens.AccessToken);
        request.Content = content;
        return user.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> SendAsync(string token, HttpMethod method, string path, HttpContent? content = null)
    {
        var request = AuthFlow.WithBearer(method, path, token);
        request.Content = content;
        return Anonymous().SendAsync(request);
    }

    private sealed record Bot(Guid UserId, string ClientId, string Secret);

    private sealed record BotBody(string ClientId, bool HasSecret);

    private sealed record MemberBody(MeUser User, string Role, string Kind, string Etag, BotBody? Bot);

    private sealed record MemberListBody(List<MemberBody> Items);

    private sealed record CredentialsBody(string ClientId, string ClientSecret);

    private sealed record CreatedBotBody(MemberBody Member, CredentialsBody Credentials);
}
