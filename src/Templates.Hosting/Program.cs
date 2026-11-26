using Authentication.Hosting;
using Authentication.Grounding;
using Authentication.Spaces;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using VSlices.Spaces.Authentication;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Templates.Grounding;
using Templates.Grounding.DataAccess;
using Templates.Spaces.Definitions;
using Templates.Work.Items.Features;
using Templates.Work.Items;
using VSlices.Work.Algebra;

var builder = WebApplication.CreateBuilder(args);
// BEGIN TEMPLATE EXAMPLE: registrations
var connectionString = builder.Configuration.GetConnectionString("Database");
if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddDbContextFactory<ItemsDbContext>(
        options => options.UseSqlServer(connectionString));
    builder.Services.AddSingleton<EfItemsRepository>();
    builder.Services.AddSingleton<ItemAlgebra>(services =>
    {
        var adapter = services.GetRequiredService<EfItemsRepository>();
        return new(adapter, adapter, adapter);
    });
}
else
{
    builder.Services.AddSingleton<InMemoryItemsRepository>();
    builder.Services.AddSingleton<ItemAlgebra>(services =>
    {
        var adapter = services.GetRequiredService<InMemoryItemsRepository>();
        return new(adapter, adapter, adapter);
    });
}
builder.Services.AddSingleton<TemplateRuntimeFactory>();
// END TEMPLATE EXAMPLE: registrations

// Account Service issues the real SSO cookie. This consumer only validates it.
// Production interoperability additionally requires an explicitly provisioned,
// authorized shared Data Protection keyring (not supplied by this template).
builder.Services.AddDataProtection()
    .SetApplicationName(ServiuAuthenticationDefaults.DataProtectionApplicationName);
builder.Services.AddServiuCookieAuthentication(
    ServiuAuthenticationDefaults.Scheme,
    options =>
    {
        options.Cookie.Name = ServiuAuthenticationDefaults.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.Path = "/";

        // Minimal APIs return HTTP status codes, not interactive login redirects.
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });

// Do not equate an arbitrary authenticated cookie principal with a valid
// Serviu account. Reuse the semantic identity transformer from Authentication.
const string recognizedSessionPolicy = "Serviu.RecognizedSession";
builder.Services.AddAuthorization(options =>
    options.AddPolicy(recognizedSessionPolicy, policy =>
        policy.AddAuthenticationSchemes(ServiuAuthenticationDefaults.Scheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
            {
                var identities = context.User.Identities
                    .Where(identity => identity.IsAuthenticated).ToArray();
                return identities.Length == 1 &&
                       ServiuIdentityInputTransformation.Transform(identities[0])
                           .Bind(ServiuIdentity.Transform).IsSucc;
            })));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/healthz", () => Results.Ok(new { status = "alive" }));

// BEGIN TEMPLATE EXAMPLE: endpoint-group
// Only an authenticated cookie may reach the example operations.
// Authentication alone is not authorization to a particular business resource.
var items = app.MapGroup("/internal/items").RequireAuthorization(recognizedSessionPolicy);

// END TEMPLATE EXAMPLE: endpoint-group

// BEGIN TEMPLATE EXAMPLE: endpoint-actions
items.MapPost("", (ItemBody body, TemplateRuntimeFactory factory) =>
{
    var name = ItemName.Transform(new(body.Name ?? string.Empty));
    var id = ItemId.Transform(new(Guid.NewGuid()));
    return (from validId in id
            from validName in name
            select (validId, validName)).Match(
        Succ: valid => Run(() => CreateItem.Get(new(valid.validId, valid.validName)).Run(factory.Create()), created: true),
        Fail: _ => Results.BadRequest(new { error = "invalid_item" }));
});
items.MapGet("/{id:guid}", (Guid id, TemplateRuntimeFactory factory) =>
    ParseId(id).Match(
        Succ: valid => Run(() => ReadItem.Get(new(valid)).Run(factory.Create())),
        Fail: _ => Results.BadRequest(new { error = "invalid_id" })));
items.MapPut("/{id:guid}", (Guid id, ItemBody body, TemplateRuntimeFactory factory) =>
    (from validId in ParseId(id)
     from name in ItemName.Transform(new(body.Name ?? string.Empty))
     select (validId, name)).Match(
        Succ: valid => Run(() => UpdateItem.Get(new(valid.validId, valid.name)).Run(factory.Create())),
        Fail: _ => Results.BadRequest(new { error = "invalid_item" })));
items.MapDelete("/{id:guid}", (Guid id, TemplateRuntimeFactory factory) =>
    ParseId(id).Match(
        Succ: valid => Run(() => DeleteItem.Get(new(valid)).Run(factory.Create())),
        Fail: _ => Results.BadRequest(new { error = "invalid_id" })));
// END TEMPLATE EXAMPLE: endpoint-actions


app.Run();

// BEGIN TEMPLATE EXAMPLE: helpers
static Fin<ItemId> ParseId(Guid raw) => ItemId.Transform(new(raw));

static IResult Run<T>(Func<Fin<T>> command, bool created = false)
{
    try
    {
        var result = command();
        return result.Match(
            Succ: value => Results.Json(value, statusCode: created ? 201 : 200),
            Fail: error => error.IsExceptional
                ? Results.Problem(title: "Operation unavailable", statusCode: 500)
                : Results.Conflict(new { error = "operation_rejected" }));
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = "not_found" });
    }
    catch (DbUpdateException)
    {
        return Results.Conflict(new { error = "persistence_conflict" });
    }
}

public sealed record ItemBody(string? Name);

public sealed class TemplateRuntimeFactory(ItemAlgebra algebra)
{
    public ItemAlgebra Create() => algebra;
}
// END TEMPLATE EXAMPLE: helpers

public partial class Program { }
