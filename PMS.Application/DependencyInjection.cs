using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PMS.Application.Services.Interfaces;
using PMS.Application.Services.Implementations;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Assistant.Flows;
using PMS.Application.Services.Assistant.Tools;

namespace PMS.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<PMS.Application.Common.Interfaces.IAccessScope, PMS.Application.Common.AccessScope>();
        // A host with a real hub registers its own IChatAccessSync before this call; this is the fallback.
        services.TryAddSingleton<PMS.Application.Common.Interfaces.IChatAccessSync, PMS.Application.Common.Interfaces.NullChatAccessSync>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IMasterService, MasterService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ITeamService, TeamService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<ITaskService, TaskService>();
        services.AddScoped<ITaskListService, TaskListService>();
        services.AddScoped<IIssueService, IssueService>();
        services.AddScoped<IMilestoneService, MilestoneService>();
        services.AddScoped<ITimeLogService, TimeLogService>();
        services.AddScoped<ITimesheetService, TimesheetService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentFileService, DocumentFileService>();
        services.AddScoped<ICredentialService, CredentialService>();
        services.AddScoped<IProjectLinkService, ProjectLinkService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IPersonalAccessTokenService, PersonalAccessTokenService>();
        services.AddScoped<IMcpWriteSafetyService, McpWriteSafetyService>();
        services.AddScoped<IMcpAuditService, McpAuditService>();
        services.AddScoped<IProjectNoteService, ProjectNoteService>();
        services.AddScoped<IProjectGroupService, ProjectGroupService>();
        services.AddScoped<IProjectTemplateService, ProjectTemplateService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IAssistantTool, MyDetailsTool>();
        services.AddScoped<IAssistantTool, MyPermissionsTool>();
        services.AddScoped<IAssistantTool, ProjectsTool>();
        services.AddScoped<IAssistantTool, TasksTool>();
        services.AddScoped<IAssistantTool, TaskListsTool>();
        services.AddScoped<IAssistantTool, IssuesTool>();
        services.AddScoped<IAssistantTool, MilestonesTool>();
        services.AddScoped<IAssistantTool, TimeLogsTool>();
        services.AddScoped<IAssistantTool, RequestFormTool>();
        services.AddScoped<IAssistantToolRegistry, AssistantToolRegistry>();
        services.AddScoped<IAssistantCreateFlow, TaskCreateFlow>();
        services.AddScoped<IAssistantCreateFlow, TaskListCreateFlow>();
        services.AddScoped<IAssistantCreateFlow, ProjectCreateFlow>();
        services.AddScoped<IAssistantCreateFlow, IssueCreateFlow>();
        services.AddScoped<IAssistantCreateFlow, MilestoneCreateFlow>();
        services.AddScoped<IAssistantFlowEngine, AssistantFlowEngine>();
        services.AddScoped<IAssistantHistoryService, AssistantHistoryService>();
        services.AddScoped<IAssistantAgent, AssistantAgent>();
        return services;
    }
}
