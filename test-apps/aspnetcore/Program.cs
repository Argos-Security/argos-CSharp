using System.Collections.Generic;
using System.Linq;
using Argos;
using Argos.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var apiKey = System.Environment.GetEnvironmentVariable("ARGOS_API_KEY")
             ?? "argus_env_f52569707c0778c53a85203022e59a95";

builder.Services.AddArgos(o =>
{
    o.ApiKey  = apiKey;
    o.BaseUrl = "https://api.argossecops.com";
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
