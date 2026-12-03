using System.Collections.Generic;
using System.Linq;
using Argos;
using Argos.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var apiKey = System.Environment.GetEnvironmentVariable("ARGOS_API_KEY")
             ?? "demo-key";
// Overridable so CI can point the demo at the hermetic mock gateway
// (test-apps/_scripts/mock-argos.py) instead of the hosted API.
var baseUrl = System.Environment.GetEnvironmentVariable("ARGOS_BASE_URL")
              ?? "https://api.argossecops.com";

builder.Services.AddArgos(o =>
{
    o.ApiKey  = apiKey;
    o.BaseUrl = baseUrl;
});

var app = builder.Build();
app.UseArgos(new ArgosMiddlewareConfig
{
    Mode = "sync",
    ExcludePaths = new List<string> { "/health" },
});

var todos = new List<Todo>
{
    new(1, "Learn C#",           false),
    new(2, "Integrate Argos",    true),
};
var nextId = 3;

app.MapGet("/",          () => Results.Ok(new { ok = true, framework = "aspnetcore" }));
app.MapGet("/api/todos", () => Results.Ok(todos));
app.MapPost("/api/todos", (TodoInput input) =>
{
    var todo = new Todo(nextId++, input.Text ?? "", false);
    todos.Add(todo);
    return Results.Ok(todo);
});

var port = System.Environment.GetEnvironmentVariable("PORT") ?? "18701";
app.Run($"http://0.0.0.0:{port}");

record Todo(int Id, string Text, bool Completed);
record TodoInput(string? Text);
