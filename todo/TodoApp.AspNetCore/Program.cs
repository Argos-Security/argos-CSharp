using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Argos;
using Argos.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var apiKey = Environment.GetEnvironmentVariable("ARGOS_API_KEY") ?? "argus_env_f52569707c0778c53a85203022e59a95";

builder.Services.AddArgos(options =>
{
    options.ApiKey = apiKey;
    options.BaseUrl = "https://api.argossecops.com";
    options.AutoBlockOnBlock = true;
});

var app = builder.Build();

var argosClient = app.Services.GetRequiredService<IArgosClient>();
app.Lifetime.ApplicationStarted.Register(async () => await argosClient.InitializeAsync());

app.UseArgos(new ArgosMiddlewareConfig
{
    Mode = "sync",
    IncludeHeaders = true,
    IncludeBody = true,
    ExcludePaths = new List<string> { "/health" },
});

app.UseDefaultFiles();
app.UseStaticFiles();

var todos = new List<Todo>
{
    new() { Id = 1, Text = "Learn C# Minimal APIs", Completed = false },
    new() { Id = 2, Text = "Integrate Argos Security", Completed = true }
};
var nextId = 3;

app.MapGet("/api/todos", () => Results.Ok(todos));

app.MapPost("/api/todos", (TodoInput input) =>
{
    var todo = new Todo { Id = nextId++, Text = input.Text, Completed = false };
    todos.Add(todo);
    return Results.Ok(todo);
});

app.MapDelete("/api/todos/{id:int}", (int id) =>
{
    todos.RemoveAll(t => t.Id == id);
    return Results.Ok(new { success = true });
});

app.MapPatch("/api/todos/{id:int}", (int id, TodoUpdate input) =>
{
    var todo = todos.FirstOrDefault(t => t.Id == id);
    if (todo != null)
    {
        todo.Completed = input.Completed;
        return Results.Ok(todo);
    }
    return Results.NotFound(new { error = "Not found" });
});

// Argos admin: spec validator status
app.MapGet("/api/argos/spec-status", () =>
{
    var sv = argosClient.SpecValidator;
    return Results.Ok(new
    {
        loaded      = sv.IsLoaded,
        last_fetch  = sv.LastFetch?.ToString("o"),
        ttl_seconds = 3600,
        path_count  = sv.PathCount,
    });
});

// Argos admin: run a manual spec validation
app.MapPost("/api/argos/validate", async (ValidateInput input) =>
{
    var result = await argosClient.SpecValidator.ValidateAsync(
        input.Method ?? "GET",
        input.Path   ?? "/",
        body: input.Body);
    return result == null
        ? Results.Ok(new { skipped = true, reason = "spec not loaded" })
        : Results.Ok(result);
});

app.Run("http://localhost:3001");

class Todo
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool Completed { get; set; }
}

class TodoInput
{
    public string Text { get; set; } = string.Empty;
}

class TodoUpdate
{
    public bool Completed { get; set; }
}

class ValidateInput
{
    public string? Method { get; set; }
    public string? Path   { get; set; }
    public string? Body   { get; set; }
}
