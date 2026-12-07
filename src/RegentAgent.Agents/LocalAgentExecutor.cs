using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using RegentAgent.Contracts.Runtime;

namespace RegentAgent.Agents;

public sealed class LocalAgentExecutor(HttpClient gateway) : IAgentExecutor
{
    public async Task<AgentResult> ExecuteAsync(TaskClaim task, CancellationToken cancellationToken)
    {
        var prompt = $"""
            You are completing an assigned company task.
            Task type: {task.TaskType}
            Title: {task.Title}
            Produce a concise markdown result with Summary, Actions, and Evidence sections.
            """;
        var modelRoute = task.Model;
        var protocol = modelRoute?.Protocol ?? "Local";
        var model = modelRoute?.ModelId ?? "local-cheap";
        var anthropic = protocol == "Anthropic";
        object payload = anthropic
            ? new { model, max_tokens = 512, messages = new[] { new { role = "user", content = prompt } } }
            : new { model, messages = new[] { new { role = "user", content = prompt } }, max_tokens = 512 };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            anthropic ? "/v1/messages" : "/v1/chat/completions")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", task.AssignmentToken);
        request.Headers.Add("X-Regent-Tenant", task.TenantId.ToString());
        request.Headers.Add("X-Regent-Employee-Id", task.EmployeeId.ToString());
        request.Headers.Add("X-Regent-Task-Id", task.TaskId.ToString());
        request.Headers.Add("X-Regent-Model", model);
        if (!string.IsNullOrWhiteSpace(modelRoute?.KeyRef))
            request.Headers.Add("X-Regent-Key-Ref", modelRoute.KeyRef);
        if (!string.IsNullOrWhiteSpace(modelRoute?.BaseUrl))
            request.Headers.Add("X-Regent-Provider-Base-Url", modelRoute.BaseUrl);
        if (modelRoute?.InputPricePerMillion is { } inputPrice
            && modelRoute.OutputPricePerMillion is { } outputPrice
            && !string.IsNullOrWhiteSpace(modelRoute.Currency))
        {
            request.Headers.Add("X-Regent-Price-Input", inputPrice.ToString(CultureInfo.InvariantCulture));
            request.Headers.Add("X-Regent-Price-Output", outputPrice.ToString(CultureInfo.InvariantCulture));
            request.Headers.Add("X-Regent-Price-Currency", modelRoute.Currency);
            request.Headers.Add("X-Regent-Price-Version", modelRoute.PriceVersion ?? "controlplane-catalog");
        }
        using var response = await gateway.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;
        var text = anthropic
            ? root.GetProperty("content")[0].GetProperty("text").GetString()
            : root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        var output = $"# {task.Title}\n\n## Summary\n\n{text ?? "Task completed."}\n\n## Actions\n\n- Executed by employee Agent {task.EmployeeId} through Runner {task.RunnerId}.\n\n## Evidence\n\n- Task: {task.TaskId}\n- Type: {task.TaskType}\n- Model: {model}\n";
        return new AgentResult(output, "Done",
            [$"task:{task.TaskId}", $"provider:{modelRoute?.Provider ?? "local"}", $"employee:{task.EmployeeId}"]);
    }
}
