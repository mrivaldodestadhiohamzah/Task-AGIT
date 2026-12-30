using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AccessHub.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace AccessHub.Tests;

public sealed class HubFixture : IAsyncLifetime
{
    private readonly string database = $"accesshub_test_{Guid.NewGuid():N}";
    private string adminConnection = "";
    private bool created;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ACCESSHUB_TEST_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=postgres;Username=accesshub;Password=accesshub_dev")
        { Database = "postgres", Pooling = false };
        adminConnection = settings.ConnectionString;
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();
        await using (var cmd = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin)) await cmd.ExecuteNonQueryAsync();
        created = true;
        settings.Database = database;
        settings.Pooling = true;
        Factory = new TestFactory(settings.ConnectionString);
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<HubDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null) await Factory.DisposeAsync();
        if (!created) return;
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE \"{database}\" WITH (FORCE)", admin);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class TestFactory(string connection) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<HubDbContext>>();
                services.RemoveAll<HubDbContext>();
                services.AddDbContext<HubDbContext>(options => options.UseNpgsql(connection));
            });
        }
    }
}

public sealed class WorkflowTests(HubFixture fixture) : IClassFixture<HubFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient client = fixture.Factory.CreateClient();

    private async Task<HttpResponseMessage> Send(string user, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        request.Headers.Add("X-Demo-User", $"{user}@example.local");
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {content}");
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    private static object Payload(Guid id, string environment = "NonProduction", string level = "Read", int app = 1, string justification = "Business need") =>
        new { clientRequestId = id, applicationId = app, environment, accessLevel = level, justification };

    private async Task<JsonElement> Create(string environment = "NonProduction", string level = "Read", int app = 1, string user = "alice") =>
        await Read(await Send(user, "/api/requests", Payload(Guid.NewGuid(), environment, level, app)), HttpStatusCode.Created);

    private static string Id(JsonElement r) => r.GetProperty("id").GetString()!;
    private static int Version(JsonElement r) => r.GetProperty("version").GetInt32();
    private static string Status(JsonElement r) => r.GetProperty("status").GetString()!;
    private Task<HttpResponseMessage> Decide(string user, JsonElement r, bool approve = true, string? reason = null) =>
        Send(user, $"/api/requests/{Id(r)}/{(approve ? "approve" : "reject")}", new { version = Version(r), reason });

    [Fact]
    public async Task SeedAndStandardApproval()
    {
        var users = await Read(await Send("alice", "/api/demo/users"));
        Assert.Equal(5, users.GetArrayLength());
        var apps = await Read(await Send("alice", "/api/applications"));
        Assert.Equal(2, apps.GetArrayLength());
        var r = await Create();
        Assert.Equal("PendingManager", Status(r));
        Assert.False(r.GetProperty("isHighRisk").GetBoolean());
        var approved = await Read(await Decide("bob", r));
        Assert.Equal("Approved", Status(approved));
        Assert.Equal(2, approved.GetProperty("events").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide("bob", approved)).StatusCode);
    }

    [Theory]
    [InlineData("Production", "Read", 1, "carol")]
    [InlineData("NonProduction", "Admin", 2, "dana")]
    public async Task HighRiskRequiresAssignedOwner(string environment, string level, int app, string owner)
    {
        var r = await Create(environment, level, app);
        Assert.True(r.GetProperty("isHighRisk").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(owner, r)).StatusCode);
        var pending = await Read(await Decide("bob", r));
        Assert.Equal("PendingOwner", Status(pending));
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(owner == "carol" ? "dana" : "carol", pending)).StatusCode);
        var approved = await Read(await Decide(owner, pending));
        Assert.Equal("Approved", Status(approved));
        Assert.Equal(3, approved.GetProperty("events").GetArrayLength());
    }

    [Fact]
    public async Task AuthorizationValidationAndRejection()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send("unknown", "/api/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("alice", "/api/requests", Payload(Guid.Empty))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("alice", "/api/requests", Payload(Guid.NewGuid(), justification: "  "))).StatusCode);
        var r = await Create();
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide("erin", r)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide("alice", r)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("dana", $"/api/requests/{Id(r)}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Decide("bob", r, false, " ")).StatusCode);
        var rejected = await Read(await Decide("bob", r, false, "Not required"));
        Assert.Equal("Rejected", Status(rejected));
        Assert.Equal("Not required", rejected.GetProperty("events")[1].GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide("bob", rejected)).StatusCode);
        var own = await Create(user: "carol");
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide("carol", own)).StatusCode);
        await Read(await Send("erin", "/api/requests?scope=all"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("alice", "/api/requests?scope=all")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentDuplicateSubmissionProducesOneRequestAndOneAuditEvent()
    {
        var id = Guid.NewGuid();
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Send("alice", "/api/requests", Payload(id))));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.OK }));
        var results = await Task.WhenAll(responses.Select(async r => await Read(r, r.StatusCode)));
        Assert.Single(results.Select(Id).Distinct());
        Assert.All(results, r => Assert.Equal(1, r.GetProperty("events").GetArrayLength()));
        Assert.Equal(HttpStatusCode.Conflict, (await Send("alice", "/api/requests", Payload(id, level: "Admin"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send("dana", "/api/requests", Payload(id))).StatusCode);
    }

    [Fact]
    public async Task ConcurrentDecisionsHaveOneWinnerAndOneAuditTransition()
    {
        var r = await Create();
        var responses = await Task.WhenAll(Decide("bob", r), Decide("bob", r, false, "Not needed"));
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Conflict);
        var latest = await Read(await Send("alice", $"/api/requests/{Id(r)}"));
        Assert.Equal(2, Version(latest));
        Assert.Equal(2, latest.GetProperty("events").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide("bob", r)).StatusCode);
    }

    [Fact]
    public async Task InboxRoutesToAssignedApproverAndOwnerCanReject()
    {
        var r = await Create("Production");
        var managerInbox = await Read(await Send("bob", "/api/requests?scope=inbox"));
        Assert.Contains(managerInbox.EnumerateArray(), x => Id(x) == Id(r));
        var ownerInbox = await Read(await Send("carol", "/api/requests?scope=inbox"));
        Assert.DoesNotContain(ownerInbox.EnumerateArray(), x => Id(x) == Id(r));
        var pending = await Read(await Decide("bob", r));
        ownerInbox = await Read(await Send("carol", "/api/requests?scope=inbox"));
        Assert.Contains(ownerInbox.EnumerateArray(), x => Id(x) == Id(r));
        var rejected = await Read(await Decide("carol", pending, false, "Production access is unnecessary"));
        Assert.Equal("Rejected", Status(rejected));
        Assert.Equal(3, rejected.GetProperty("events").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide("carol", rejected)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("carol", "/api/requests", Payload(Guid.NewGuid(), "Production"))).StatusCode);
    }

    [Fact]
    public async Task LocalFrontendOriginCanPreflightDemoHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/requests");
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "x-demo-user,content-type");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://localhost:3000", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}
