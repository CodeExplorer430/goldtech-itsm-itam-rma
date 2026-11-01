var builder = WebApplication.CreateBuilder(args);

// Bootstrap-only endpoint: production resource policies are NOT implemented yet.
builder.Services.AddOpenApi();
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options => options.AddPolicy("LocalWeb", policy => policy
        .WithOrigins("http://localhost:5173")
        .WithMethods("GET")
        .AllowAnyHeader()));
}

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseCors("LocalWeb");
}
else
{
    // Hosting behind a trusted HTTPS reverse proxy requires reviewed configuration.
    app.UseHttpsRedirection();
}

app.MapGet("/health/live", () => Results.Ok(new
{
    service = "goldtech-api",
    status = "up",
    phase = "bootstrap"
})).WithName("HealthLive").WithTags("System");

app.Run();

// Allows future WebApplicationFactory integration tests.
public partial class Program { }
