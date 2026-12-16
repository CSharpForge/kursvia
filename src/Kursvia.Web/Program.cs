using Kursvia.Infrastructure;
using Kursvia.Infrastructure.Data;
using Kursvia.Infrastructure.Email;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKursviaCore(builder.Configuration);
builder.Services.AddKursviaContentAccess(builder.Configuration);
// Confirmation and reset emails go through mailgate; outside Development the app does not start without it (ACC-008).
builder.Services.AddKursviaEmail(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddControllers();

// Accounts arrive with accounts.md (ASP.NET Core Identity); until then a cookie scheme keeps every endpoint closed.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "__Host-kursvia";
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Events.OnRedirectToLogin = c =>
        {
            c.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<KursviaDbContext>().Database.MigrateAsync();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await app.RunAsync();

/// <summary>Entry point, public so the end-to-end tests can host the app with WebApplicationFactory.</summary>
public partial class Program;
