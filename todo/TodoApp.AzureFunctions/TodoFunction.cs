using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace TodoApp.AzureFunctions;

public class TodoFunction
{
    private static readonly List<Todo> _todos = new()
    {
        new Todo { Id = 1, Text = "Learn Azure Functions", Completed = false },
        new Todo { Id = 2, Text = "Integrate Argos Security", Completed = true }
    };

    [Function("GetTodos")]
    public HttpResponseData GetTodos([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "todos")] HttpRequestData req)
    {
        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add("Content-Type", "application/json");
        response.WriteString(JsonSerializer.Serialize(_todos));
        return response;
    }
}

public class Todo
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool Completed { get; set; }
}
