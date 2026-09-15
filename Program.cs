using System.Text;
using BulkDataProcessingPlatform.Api;
using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Entities;
using BulkDataProcessingPlatform.Api.OpenApi;
using BulkDataProcessingPlatform.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json.Serialization;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Options;
using BulkDataProcessingPlatform.Api.Processing;
using BulkDataProcessingPlatform.Api.Storage;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);


builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecuritySchemeTransformer>());
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IAuthService, AuthService>();

builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
builder.Services.Configure<ProcessingOptions>(builder.Configuration.GetSection("Processing"));
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = long.MaxValue);

builder.Services.AddSingleton<IBlobStorage, LocalBlobStorage>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IJobService, JobService>();
builder.Services.AddScoped<IJobRunner, JobRunner>();
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHealthChecks();

var jwt = builder.Configuration.GetSection("Jwt");
var signingKey = jwt["Key"] ?? throw new InvalidOperationException("Jwt:Key is not configured.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    });

var app = builder.Build();

// Migrate under a Postgres advisory lock so several instances starting together apply it once, then seed admin.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection is not configured.");

    await using (var lockConnection = new NpgsqlConnection(connectionString))
    {
        await lockConnection.OpenAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(727001)", lockConnection))
            await acquire.ExecuteNonQueryAsync();

        await db.Database.MigrateAsync();

        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(727001)", lockConnection))
            await release.ExecuteNonQueryAsync();
    }

    var seed = builder.Configuration.GetSection("Seed");
    var adminUsername = seed["AdminUsername"];
    var adminPassword = seed["AdminPassword"];
    if (!string.IsNullOrWhiteSpace(adminUsername) && !string.IsNullOrWhiteSpace(adminPassword)
        && !await db.Users.AnyAsync(u => u.Username == adminUsername))
    {
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        var admin = new User { Username = adminUsername, PasswordHash = string.Empty, Role = Role.Admin };
        admin.PasswordHash = hasher.HashPassword(admin, adminPassword);
        admin.CreatedBy = admin.Id;
        db.Users.Add(admin);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // another instance seeded first; unique index on Username guarantees a single admin row
        }
    }

    await scope.ServiceProvider.GetRequiredService<IBlobStorage>().EnsureReadyAsync(CancellationToken.None);
}

app.UseHttpsRedirection();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "v1"));
}

app.UseAuthentication();

app.UseAuthorization();

app.MapHealthChecks("/health");

app.MapControllers();

app.Run();
