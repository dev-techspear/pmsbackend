using System.Text.Json;
using System.Text.RegularExpressions;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Infrastructure.Services.Llm;

/// <summary>
/// Development/E2E stand-in for NVIDIA. Maps common user phrases to tool calls or plain text.
/// Never used when <c>Assistant:UseFakeLlm</c> is false.
/// </summary>
public sealed class LocalFakeLlmClient : ILlmClient
{
    private static readonly Regex CreateTask = new(@"\bcreate\b.*\btask\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CreateTaskList = new(@"\bcreate\b.*\btask\s*list\b|\bcreate\b.*\btasklist\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CreateProject = new(@"\bcreate\b.*\bproject\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CreateIssue = new(@"\bcreate\b.*\b(issue|bug|defect)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CreateMilestone = new(@"\bcreate\b.*\bmilestone\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ListProjects = new(@"\b(list|show|my)\b.*\bprojects?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ListTasks = new(@"\b(list|show|my|open)\b.*\btasks?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        var lastUser = request.Messages.LastOrDefault(m => m.Role == AppConstants.AssistantRoleUser);
        var text = lastUser?.Content ?? "";

        // After a tool round, finish with a short chat reply.
        if (request.Messages.Any(m => m.Role == AppConstants.AssistantRoleTool))
        {
            return Task.FromResult(new LlmResult
            {
                Content = "Here is what I found.",
            });
        }

        if (CreateTaskList.IsMatch(text))
            return Task.FromResult(FormCall(AppConstants.AssistantFormCreateTaskList));
        if (CreateTask.IsMatch(text))
            return Task.FromResult(FormCall(AppConstants.AssistantFormCreateTask));
        if (CreateProject.IsMatch(text))
            return Task.FromResult(FormCall(AppConstants.AssistantFormCreateProject));
        if (CreateIssue.IsMatch(text))
            return Task.FromResult(FormCall(AppConstants.AssistantFormCreateIssue));
        if (CreateMilestone.IsMatch(text))
            return Task.FromResult(FormCall(AppConstants.AssistantFormCreateMilestone));
        if (ListProjects.IsMatch(text))
            return Task.FromResult(ToolCall(AppConstants.AssistantToolProjects, """{"scope":"all"}"""));
        if (ListTasks.IsMatch(text))
            return Task.FromResult(ToolCall(AppConstants.AssistantToolTasks, """{"scope":"mine"}"""));

        return Task.FromResult(new LlmResult
        {
            Content = "Local fake LLM is on. Try “Create a task”, “List active projects”, or “Show my open tasks”.",
        });
    }

    private static LlmResult FormCall(string formType) =>
        ToolCall(
            AppConstants.AssistantToolRequestForm,
            JsonSerializer.Serialize(new Dictionary<string, string> { ["form_type"] = formType }));

    private static LlmResult ToolCall(string name, string argumentsJson) =>
        new()
        {
            ToolCalls =
            [
                new LlmToolCall
                {
                    Id = $"local-{Guid.NewGuid():N}"[..16],
                    Name = name,
                    ArgumentsJson = argumentsJson,
                },
            ],
        };
}
