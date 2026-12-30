using System.Text.Json.Serialization;
using AccessHub.Api;
using Microsoft.EntityFrameworkCore;

var migrate = args.Contains("--migrate");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--migrate").ToArray());
var connection = builder.Configuration.GetConnectionString("Hub")
    ?? "Host=localhost;Port=5432;Database=accesshub;Username=accesshub;Password=accesshub_dev";
builder.Services.AddDbContext<HubDbContext>(options => options.UseNpgsql(connection));
builder.Services.AddScoped<Workflow>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration["FrontendOrigin"] ?? "http://localhost:3000")
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
if (migrate)
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<HubDbContext>().Database.MigrateAsync();
    return;
}

app.UseCors();
app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (HubError error)
    {
        await Results.Problem(statusCode: error.Status, title: "Request could not be completed", detail: error.Message)
            .ExecuteAsync(context);
    }
});
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") && context.Request.Path != "/api/demo/users")
    {
        var email = context.Request.Headers["X-Demo-User"].ToString().Trim().ToLowerInvariant();
        var db = context.RequestServices.GetRequiredService<HubDbContext>();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Email == email, context.RequestAborted);
        if (user is null) throw new HubError(401, "Select a valid seeded demo user.");
        context.Items["actor"] = user;
    }
    await next(context);
});

static HubUser Actor(HttpContext context) => (HubUser)context.Items["actor"]!;
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/demo/users", async (HubDbContext db, CancellationToken ct) =>
    await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.Id, x.Name, x.Email, x.ManagerId, x.IsAuditor }).ToListAsync(ct));
app.MapGet("/api/applications", async (HubDbContext db, CancellationToken ct) =>
    await db.Applications.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.Id, x.Name, x.OwnerId }).ToListAsync(ct));
app.MapGet("/api/requests", async (HttpContext context, Workflow workflow, string? scope, CancellationToken ct) =>
    await workflow.List(Actor(context), scope ?? "mine", ct));
app.MapGet("/api/requests/{id:guid}", async (Guid id, HttpContext context, Workflow workflow, CancellationToken ct) =>
    await workflow.Get(Actor(context), id, ct));
app.MapPost("/api/requests", async (CreateRequest input, HttpContext context, Workflow workflow, CancellationToken ct) =>
{
    var result = await workflow.Create(Actor(context), input, ct);
    return result.Created ? Results.Created($"/api/requests/{result.Request.Id}", result.Request) : Results.Ok(result.Request);
});
app.MapPost("/api/requests/{id:guid}/approve", async (Guid id, Decision input, HttpContext context, Workflow workflow, CancellationToken ct) =>
    await workflow.Decide(Actor(context), id, input, true, ct));
app.MapPost("/api/requests/{id:guid}/reject", async (Guid id, Decision input, HttpContext context, Workflow workflow, CancellationToken ct) =>
    await workflow.Decide(Actor(context), id, input, false, ct));
app.Run();

public partial class Program { }
