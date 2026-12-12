var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.Run();

/// <summary>Entry point, public so the end-to-end tests can host the app with WebApplicationFactory.</summary>
public partial class Program;
