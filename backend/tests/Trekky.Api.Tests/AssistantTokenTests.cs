using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Trekky.SharedKernel;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-64 (ADR-0045): the desktop app exchanges the signed-in user's access token for a short-lived assistant token.
/// It acts as that user under the same role and workflow rules, passes only ReadWork and EditWork, and its changes show
/// in history as the user "via Assistant".
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AssistantTokenTests(TrekkyApiFactory factory)
{
    [Fact]
    public async Task The_desktop_app_gets_a_short_lived_assistant_token_that_acts_as_the_user()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory, "Assistant Org");
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);

        var response = await AuthFlow.ExchangeForAssistantAsync(user.Client, desktop.AccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.TryGetProperty("refresh_token", out _));
        Assert.InRange(body.GetProperty("expires_in").GetInt32(), 540, 600);
        var token = body.GetProperty("access_token").GetString()!;
        var payload = AuthFlow.DecodeJwtPart(token, 1);
        var own = AuthFlow.DecodeJwtPart(desktop.AccessToken, 1);
        Assert.Equal("assistant", payload.GetProperty("via").GetString());
        Assert.Equal(own.GetProperty("sub").GetString(), payload.GetProperty("sub").GetString());
        Assert.Equal(own.GetProperty("org_id").GetString(), payload.GetProperty("org_id").GetString());
        Assert.Equal(own.GetProperty("role").GetString(), payload.GetProperty("role").GetString());
        Assert.False(own.TryGetProperty("via", out _));

        var me = await GetAsync<MeBody>(user.Client, token, "/api/v1/me");
        Assert.Equal(user.Email, me.User.Email);
    }

    [Fact]
    public async Task Only_the_desktop_apps_own_access_token_can_be_exchanged()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);

        // The web client has no assistant (ADR-0031): it may not use the grant, nor may its token be exchanged.
        Assert.Equal(HttpStatusCode.BadRequest, (await AuthFlow.ExchangeForAssistantAsync(user.Client, desktop.AccessToken, AuthFlow.Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AuthFlow.ExchangeForAssistantAsync(user.Client, user.Tokens.AccessToken)).StatusCode);

        // Not a refresh token, not garbage, and not an assistant token again (that would stretch its lifetime).
        Assert.Equal(HttpStatusCode.BadRequest, (await AuthFlow.ExchangeForAssistantAsync(
            user.Client, desktop.RefreshToken, subjectTokenType: "urn:ietf:params:oauth:token-type:refresh_token")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AuthFlow.ExchangeForAssistantAsync(user.Client, "not-a-token")).StatusCode);
        var assistant = await AuthFlow.AssistantTokenAsync(user.Client, desktop.AccessToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await AuthFlow.ExchangeForAssistantAsync(user.Client, assistant)).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_assistant_token_with_the_users_own_tokens()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(user.Client, desktop.AccessToken);

        using var logout = AuthFlow.WithBearer(HttpMethod.Post, "/api/v1/auth/logout", desktop.AccessToken);
        Assert.True((await user.Client.SendAsync(logout)).IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(user.Client, assistant, HttpMethod.Get, "/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_passed_off_as_an_access_token_is_refused()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);

        var response = await AuthFlow.ExchangeForAssistantAsync(user.Client, desktop.RefreshToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_role_change_ends_the_assistant_token_with_the_users_own_tokens()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        using var member = await AuthFlow.JoinAsync(factory, owner, "member");
        var desktop = await AuthFlow.GetTokensAsync(member.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(member.Client, desktop.AccessToken);
        var memberId = (await GetAsync<MeBody>(member.Client, assistant, "/api/v1/me")).User.Id;

        var members = await GetAsync<JsonElement>(owner.Client, owner.Tokens.AccessToken, "/api/v1/members");
        var etag = members.GetProperty("items").EnumerateArray()
            .Single(m => m.GetProperty("user").GetProperty("id").GetGuid() == memberId).GetProperty("etag").GetString();
        var change = await SendAsync(owner.Client, owner.Tokens.AccessToken, HttpMethod.Patch, $"/api/v1/members/{memberId}",
            JsonContent.Create(new { role = "viewer" }), etag);
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(member.Client, assistant, HttpMethod.Get, "/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Every_policy_outside_the_assistant_policies_turns_down_an_assistant_token()
    {
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();
        var owner = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(TrekkyClaimTypes.Role, TrekkyRoles.Owner), new Claim(TrekkyClaimTypes.Subject, Guid.CreateVersion7().ToString())], "test"));
        var assistant = new ClaimsPrincipal(new ClaimsIdentity(
            [.. owner.Claims, new Claim(TrekkyClaimTypes.Via, AssistantToken.Via)], "test"));

        var get = new DefaultHttpContext { Request = { Method = HttpMethods.Get } };
        var delete = new DefaultHttpContext { Request = { Method = HttpMethods.Delete } };

        foreach (var policy in TrekkyPolicies.Roles.Keys)
        {
            Assert.True((await authorization.AuthorizeAsync(owner, get, policy)).Succeeded, policy);
            Assert.True((await authorization.AuthorizeAsync(owner, delete, policy)).Succeeded, policy);
            Assert.Equal(
                TrekkyPolicies.AssistantPolicies.Contains(policy),
                (await authorization.AuthorizeAsync(assistant, get, policy)).Succeeded);
            // No policy lets an assistant token delete, or through without the request to judge (ADR-0045).
            Assert.False((await authorization.AuthorizeAsync(assistant, delete, policy)).Succeeded, policy);
            Assert.False((await authorization.AuthorizeAsync(assistant, policy)).Succeeded, policy);
        }

        // An endpoint that names no policy gets the fallback, which judges an assistant token the same way.
        var fallback = (await factory.Services.GetRequiredService<IAuthorizationPolicyProvider>().GetFallbackPolicyAsync())!;
        Assert.True((await authorization.AuthorizeAsync(owner, delete, fallback)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(assistant, get, fallback)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(assistant, delete, fallback)).Succeeded);

        Assert.Equal(["EditWork", "ReadWork"], TrekkyPolicies.AssistantPolicies.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_assistant_token_deletes_nothing_and_edits_no_docs_even_where_the_user_may()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(user.Client, desktop.AccessToken);
        var project = await CreateProjectAsync(user.Client, desktop.AccessToken, "NODEL");
        var item = await CreateItemAsync(user.Client, desktop.AccessToken, project, "Keep my comment");
        var comment = await SendAsync(user.Client, desktop.AccessToken, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/comments",
            JsonContent.Create(new { bodyMd = "Mine" }));
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        var commentId = (await comment.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await AssertForbiddenAsync(await SendAsync(user.Client, assistant, HttpMethod.Delete, $"/api/v1/comments/{commentId}"));
        await AssertForbiddenAsync(await SendAsync(user.Client, assistant, HttpMethod.Get, $"/api/v1/projects/{project}/docs/drafts"));
        await AssertForbiddenAsync(await SendAsync(user.Client, assistant, HttpMethod.Post, $"/api/v1/projects/{project}/docs/moves",
            JsonContent.Create(new { from = "a.md", to = "b.md" })));

        // The user's own token still may: the comment goes, by the same endpoint.
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsync(user.Client, desktop.AccessToken, HttpMethod.Delete, $"/api/v1/comments/{commentId}")).StatusCode);
    }

    [Fact]
    public async Task An_assistant_token_cannot_manage_projects_or_members_or_sign_the_user_out()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(owner.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(owner.Client, desktop.AccessToken);
        var ownerId = (await GetAsync<MeBody>(owner.Client, desktop.AccessToken, "/api/v1/me")).User.Id;

        await AssertForbiddenAsync(await SendAsync(owner.Client, assistant, HttpMethod.Post, "/api/v1/projects",
            JsonContent.Create(new { name = "Nope", key = "NOPE" })));
        await AssertForbiddenAsync(await SendAsync(owner.Client, assistant, HttpMethod.Post, "/api/v1/invites",
            JsonContent.Create(new { email = AuthFlow.NewEmail(), role = "member" })));
        await AssertForbiddenAsync(await SendAsync(owner.Client, assistant, HttpMethod.Post, "/api/v1/bots",
            JsonContent.Create(new { name = "Sneaky", role = "admin" })));
        await AssertForbiddenAsync(await SendAsync(owner.Client, assistant, HttpMethod.Patch, $"/api/v1/members/{ownerId}",
            new StringContent("""{ "role": "viewer" }""", Encoding.UTF8, "application/merge-patch+json")));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(owner.Client, assistant, HttpMethod.Post, "/api/v1/auth/logout")).StatusCode);

        // It still reads, and the user's own token still manages projects.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(owner.Client, assistant, HttpMethod.Get, "/api/v1/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(owner.Client, desktop.AccessToken, HttpMethod.Post, "/api/v1/projects",
            JsonContent.Create(new { name = "Mine", key = "MINE" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(owner.Client, assistant, HttpMethod.Get, "/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task A_viewers_assistant_reads_but_cannot_write()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var project = await CreateProjectAsync(owner.Client, owner.Tokens.AccessToken, "VAST");
        var item = await CreateItemAsync(owner.Client, owner.Tokens.AccessToken, project, "Look only");
        using var viewer = await AuthFlow.JoinAsync(factory, owner, "viewer");
        var desktop = await AuthFlow.GetTokensAsync(viewer.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(viewer.Client, desktop.AccessToken);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(viewer.Client, assistant, HttpMethod.Get, $"/api/v1/work-items/{item.Id}")).StatusCode);
        await AssertForbiddenAsync(await SendAsync(viewer.Client, assistant, HttpMethod.Post, $"/api/v1/projects/{project}/work-items",
            JsonContent.Create(new { type = "bug", title = "Nope" })));
        await AssertForbiddenAsync(await SendAsync(viewer.Client, assistant, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/status",
            JsonContent.Create(new { to = "in_progress" }), item.ETag));
        await AssertForbiddenAsync(await SendAsync(viewer.Client, assistant, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/comments",
            JsonContent.Create(new { bodyMd = "Nope" })));
    }

    [Fact]
    public async Task A_disallowed_status_move_gets_the_same_422_as_in_the_ui()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(user.Client, desktop.AccessToken);
        var project = await CreateProjectAsync(user.Client, desktop.AccessToken, "WFA");
        var item = await CreateItemAsync(user.Client, desktop.AccessToken, project, "Skip ahead");

        var asUser = await SendAsync(user.Client, desktop.AccessToken, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/status",
            JsonContent.Create(new { to = "done" }), item.ETag);
        var asAssistant = await SendAsync(user.Client, assistant, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/status",
            JsonContent.Create(new { to = "done" }), item.ETag);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, asUser.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, asAssistant.StatusCode);
        Assert.Equal(await WithoutTraceIdAsync(asUser), await WithoutTraceIdAsync(asAssistant));
    }

    [Fact]
    public async Task History_shows_changes_made_with_an_assistant_token_as_the_user_via_the_assistant()
    {
        using var user = await AuthFlow.SignedUpUserAsync(factory);
        var desktop = await AuthFlow.GetTokensAsync(user.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(user.Client, desktop.AccessToken);
        var me = await GetAsync<MeBody>(user.Client, desktop.AccessToken, "/api/v1/me");
        var project = await CreateProjectAsync(user.Client, desktop.AccessToken, "VIA");

        var item = await CreateItemAsync(user.Client, assistant, project, "Made by the assistant", type: "bug");
        var moved = await SendAsync(user.Client, desktop.AccessToken, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/status",
            JsonContent.Create(new { to = "in_progress" }), item.ETag);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);

        var history = await WaitForHistoryAsync(user.Client, desktop.AccessToken, item.Id, count: 2);

        var created = history.Single(e => e.EventType == "WorkItemCreated");
        Assert.Equal(new ActorBody("user", me.User.Id, me.User.DisplayName, "assistant"), created.Actor);
        var statusChanged = history.Single(e => e.EventType == "WorkItemStatusChanged");
        Assert.Equal(new ActorBody("user", me.User.Id, me.User.DisplayName, null), statusChanged.Actor);
    }

    private static async Task<string> WithoutTraceIdAsync(HttpResponseMessage response)
    {
        var problem = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        problem.Remove("traceId");
        return problem.ToJsonString();
    }

    private static async Task AssertForbiddenAsync(HttpResponseMessage response)
    {
        Assert.True(
            response.StatusCode == HttpStatusCode.Forbidden,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} answered {response.StatusCode}");
        var problem = await response.Content.ReadFromJsonAsync<ProblemBody>();
        Assert.Equal(403, problem?.Status);
    }

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client, string token, HttpMethod method, string path, HttpContent? content = null, string? ifMatch = null)
    {
        var request = AuthFlow.WithBearer(method, path, token);
        request.Content = content;
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string token, string path)
    {
        var response = await SendAsync(client, token, HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<Guid> CreateProjectAsync(HttpClient client, string token, string key)
    {
        var response = await SendAsync(client, token, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = $"Project {key}", key }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<CreatedItem> CreateItemAsync(HttpClient client, string token, Guid projectId, string title, string type = "task")
    {
        var response = await SendAsync(client, token, HttpMethod.Post, $"/api/v1/projects/{projectId}/work-items", JsonContent.Create(new { type, title }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new CreatedItem((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid(), response.Headers.ETag!.ToString());
    }

    /// <summary>The outbox dispatcher runs every 500 ms, so events reach the history shortly after the change.</summary>
    private static async Task<List<HistoryEventBody>> WaitForHistoryAsync(HttpClient client, string token, Guid id, int count)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var page = await GetAsync<HistoryPageBody>(client, token, $"/api/v1/work-items/{id}/history");
            if (page.Items.Count >= count)
            {
                return page.Items;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Fewer than {count} history events for {id} within 10 seconds.");
    }

    private sealed record CreatedItem(Guid Id, string ETag);

    private sealed record HistoryPageBody(List<HistoryEventBody> Items, string? NextCursor);

    private sealed record HistoryEventBody(Guid EventId, string EventType, ActorBody Actor);

    private sealed record ActorBody(string Type, Guid? Id, string? DisplayName, string? Via);
}
