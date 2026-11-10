using DotnetAPI.Database;
using DotnetAPI.Infrastructure;
using DotnetAPI.Repositories;
using DotnetAPI.Services;

var builder = WebApplication.CreateBuilder(args);

// The DB path comes from the "Database" config section, resolved against the content root,
// not the working directory. Schema changes are applied by numbered migrations at startup.
builder.Services.AddSingleton(
    DatabaseSettings.FromConfiguration(builder.Configuration, builder.Environment.ContentRootPath));
builder.Services.AddSingleton<MigrationRunner>();
builder.Services.AddSingleton<DatabaseBootstrap>();

builder.Services.AddScoped<CategoryRepository>();
builder.Services.AddScoped<TransactionRepository>();
builder.Services.AddScoped<CsvImportService>();
builder.Services.AddScoped<AnalyticsService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReact", policy =>
    {
        policy.WithOrigins("http://localhost:5173") // default Vite port
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var app = builder.Build();

var databaseSettings = app.Services.GetRequiredService<DatabaseSettings>();
app.Logger.LogInformation("Using SQLite database at {DatabasePath}", databaseSettings.DatabaseFilePath);
app.Services.GetRequiredService<DatabaseBootstrap>().Initialize();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseCors("AllowReact");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    // Local dev runs over plain HTTP (the frontend calls http://localhost:5171).
    app.UseHttpsRedirection();
}

app.UseAuthorization();
app.MapControllers();

app.Run();

// Exposes the implicit Program class to WebApplicationFactory in DotnetAPI.Tests.
public partial class Program { }
