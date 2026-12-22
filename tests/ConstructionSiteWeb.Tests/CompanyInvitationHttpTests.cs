using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyInvitationHttpTests
{
    [Fact]
    public async Task Anonymous_invitation_request_is_rejected()
    {
        using var factory = await CreateFactoryAsync();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync($"/api/v1/companies/{Guid.NewGuid():D}/invitations", new { email = "new@example.test" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Accept_requires_authentication_and_antiforgery()
    {
        using var factory = await CreateFactoryAsync();
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync("/api/v1/invitations/accept", new { token = "bad" })).StatusCode);

        using var authenticated = await AuthenticatedClientAsync(factory, "accept-csrf@example.test");
        var response = await authenticated.PostAsJsonAsync("/api/v1/invitations/accept", new { token = "bad" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unusable_invitation_response_is_generic_and_does_not_echo_token()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "accept-safe@example.test");
        var csrf = await GetCsrfAsync(client);
        const string token = "not-a-valid-invitation-token";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept")
        {
            Content = JsonContent.Create(new { token })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(token, body, StringComparison.Ordinal);
        Assert.DoesNotContain("exists", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Authenticated_request_requires_antiforgery()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "invite-csrf@example.test");
        var response = await client.PostAsJsonAsync($"/api/v1/companies/{Guid.NewGuid():D}/invitations", new { email = "new@example.test" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad address")]
    [InlineData("not-an-email")]
    public async Task Invalid_email_is_rejected_without_database_work(string email)
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "invite-validation@example.test");
        var token = await GetCsrfAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/companies/{Guid.NewGuid():D}/invitations")
        {
            Content = JsonContent.Create(new { email })
        };
        request.Headers.Add("X-CSRF-TOKEN", token);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<AuthFactory> CreateFactoryAsync()
    {
        var factory = new AuthFactory();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ConstructionSite.Data.ApplicationDbContext>().Database.EnsureCreatedAsync();
        return factory;
    }

    private static async Task<HttpClient> AuthenticatedClientAsync(AuthFactory factory, string email)
    {
        await factory.CreateConfirmedUser(email);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var csrf = await GetCsrfAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email, password = "StrongPass123" })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request)).StatusCode);
        return client;
    }

    private static async Task<string> GetCsrfAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/auth/csrf")).Content.ReadFromJsonAsync<JsonElement>())
        .GetProperty("requestToken").GetString()!;
}
