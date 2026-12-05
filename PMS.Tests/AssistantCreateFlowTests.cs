using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.DTOs.Requests;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using PMS.Tests.Fakes;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class AssistantCreateFlowTests
{
    [Fact]
    public async Task Form_submit_confirm_creates_one_task_and_double_confirm_returns_the_same()
    {
        await using var host = await Host.StartAsync();
        host.Llm.Enqueue(new LlmResult
        {
            ToolCalls =
            [
                new LlmToolCall
                {
                    Id = "form-1",
                    Name = AppConstants.AssistantToolRequestForm,
                    ArgumentsJson = """{"form_type":"create_task"}""",
                },
            ],
        });

        var form = await host.PostAsync(host.Creator, new { message = "Create a task" });
        Assert.Equal(HttpStatusCode.OK, form.Status);
        Assert.Equal(AppConstants.AssistantResponseForm, form.Data.GetProperty("response_type").GetString());
        Assert.Equal(AppConstants.AssistantFormCreateTask, form.Data.GetProperty("data").GetProperty("form_type").GetString());
        Assert.Equal(0, await host.CountTasksAsync());

        var submit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTask,
                task_name = "Ship BD017",
                project_id = host.ProjectId,
            },
        });
        Assert.Equal(HttpStatusCode.OK, submit.Status);
        Assert.Equal(AppConstants.AssistantResponseConfirmation, submit.Data.GetProperty("response_type").GetString());
        var operationId = submit.Data.GetProperty("data").GetProperty("operation_id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(operationId));
        Assert.Equal(0, await host.CountTasksAsync());

        var confirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.OK, confirm.Status);
        Assert.Equal(AppConstants.AssistantResponseChat, confirm.Data.GetProperty("response_type").GetString());
        Assert.Equal(1, await host.CountTasksAsync());
        var createdId = confirm.Data.GetProperty("data").GetProperty("id").GetInt32();
        Assert.True(createdId > 0);
        Assert.Equal("Ship BD017", confirm.Data.GetProperty("data").GetProperty("task_name").GetString());

        var again = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.OK, again.Status);
        Assert.Equal(1, await host.CountTasksAsync());
        Assert.Equal(createdId, again.Data.GetProperty("data").GetProperty("id").GetInt32());
        Assert.Equal("Already created.", again.Data.GetProperty("response").GetString());
    }

    [Fact]
    public async Task Cancel_discards_the_pending_operation_and_writes_nothing()
    {
        await using var host = await Host.StartAsync();
        var submit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTaskList,
                name = "Backlog",
                project_id = host.ProjectId,
            },
        });
        Assert.Equal(HttpStatusCode.OK, submit.Status);
        var operationId = submit.Data.GetProperty("data").GetProperty("operation_id").GetString();

        var cancel = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionCancel,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.OK, cancel.Status);
        Assert.Equal(AppConstants.AssistantCancelMessage, cancel.Data.GetProperty("response").GetString());
        Assert.Equal(0, await host.CountTaskListsAsync());
        Assert.Equal(0, await host.CountPendingAsync());
    }

    [Fact]
    public async Task Missing_create_permission_is_forbidden_on_form_and_again_on_confirm()
    {
        await using var host = await Host.StartAsync();

        host.Llm.Enqueue(new LlmResult
        {
            ToolCalls =
            [
                new LlmToolCall
                {
                    Id = "denied",
                    Name = AppConstants.AssistantToolRequestForm,
                    ArgumentsJson = """{"form_type":"create_task"}""",
                },
            ],
        });
        var form = await host.PostAsync(host.Viewer, new { message = "please create" });
        Assert.Equal(HttpStatusCode.Forbidden, form.Status);
        Assert.Equal(AppConstants.ErrorCodeForbidden, form.Error.GetProperty("code").GetString());
        Assert.Equal(AppConstants.AssistantFormPermissionMessage, form.Error.GetProperty("message").GetString());

        var submit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTask,
                task_name = "Will lose permission",
                project_id = host.ProjectId,
            },
        });
        Assert.Equal(HttpStatusCode.OK, submit.Status);
        var operationId = submit.Data.GetProperty("data").GetProperty("operation_id").GetString();

        await host.StripCreatePermissionsAsync();

        var confirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.Forbidden, confirm.Status);
        Assert.Equal(AppConstants.ErrorCodeForbidden, confirm.Error.GetProperty("code").GetString());
        Assert.Equal(AppConstants.AssistantConfirmForbiddenMessage, confirm.Error.GetProperty("message").GetString());
        Assert.Equal(0, await host.CountTasksAsync());
    }

    [Fact]
    public async Task Another_users_operation_id_is_not_found()
    {
        await using var host = await Host.StartAsync();
        var submit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTask,
                task_name = "Private pending",
                project_id = host.ProjectId,
            },
        });
        var operationId = submit.Data.GetProperty("data").GetProperty("operation_id").GetString();

        var foreign = await host.PostAsync(host.Viewer, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.NotFound, foreign.Status);
        Assert.Equal(AppConstants.ErrorCodeResourceNotFound, foreign.Error.GetProperty("code").GetString());
        Assert.Equal(AppConstants.AssistantOperationNotFoundMessage, foreign.Error.GetProperty("message").GetString());
        Assert.Equal(0, await host.CountTasksAsync());
    }

    [Fact]
    public async Task An_expired_operation_fails_with_a_clear_validation_error()
    {
        await using var host = await Host.StartAsync();
        var submit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTask,
                task_name = "Too late",
                project_id = host.ProjectId,
            },
        });
        var operationId = submit.Data.GetProperty("data").GetProperty("operation_id").GetString()!;
        await host.ExpirePendingAsync(int.Parse(operationId));

        var confirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.BadRequest, confirm.Status);
        Assert.Equal(AppConstants.ErrorCodeValidationError, confirm.Error.GetProperty("code").GetString());
        Assert.Equal(AppConstants.AssistantOperationExpiredMessage, confirm.Error.GetProperty("message").GetString());
        Assert.Equal(AppConstants.AssistantFieldOperationId, confirm.Error.GetProperty("details")[0].GetProperty("field").GetString());
        Assert.Equal(0, await host.CountTasksAsync());
    }

    [Fact]
    public async Task Server_validation_returns_field_details_and_writes_nothing()
    {
        await using var host = await Host.StartAsync();
        var missingName = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTask,
                project_id = host.ProjectId,
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingName.Status);
        Assert.Equal(AppConstants.AssistantFieldTaskName, missingName.Error.GetProperty("details")[0].GetProperty("field").GetString());
        Assert.Equal(0, await host.CountPendingAsync());

        var missingProject = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateTaskList,
                name = "No project",
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingProject.Status);
        Assert.Equal(AppConstants.AssistantFieldProjectId, missingProject.Error.GetProperty("details")[0].GetProperty("field").GetString());
        Assert.Equal(0, await host.CountTaskListsAsync());
    }

    [Fact]
    public async Task The_registered_flow_types_are_exactly_the_five_in_the_contract()
    {
        await using var host = await Host.StartAsync();
        using var scope = host.Factory.Services.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<IAssistantFlowEngine>();
        Assert.Equal(
            new[]
            {
                AppConstants.AssistantFormCreateIssue,
                AppConstants.AssistantFormCreateMilestone,
                AppConstants.AssistantFormCreateProject,
                AppConstants.AssistantFormCreateTask,
                AppConstants.AssistantFormCreateTaskList,
            },
            engine.FormTypes.ToArray());
    }

    [Fact]
    public async Task Project_issue_and_milestone_flows_create_one_each_and_match_direct_service_calls()
    {
        await using var host = await Host.StartAsync();

        var projectForm = await host.RequestFormAsync(host.Creator, AppConstants.AssistantFormCreateProject);
        Assert.Equal(HttpStatusCode.OK, projectForm.Status);
        Assert.Equal(AppConstants.AssistantResponseForm, projectForm.Data.GetProperty("response_type").GetString());
        Assert.True(projectForm.Data.GetProperty("data").TryGetProperty("prefill", out _));
        Assert.True(projectForm.Data.GetProperty("data").TryGetProperty("options", out _));

        var projectSubmit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateProject,
                account_name = "Acme",
                project_name = "Assistant Project",
                customer_name = "Cust",
                project_id_sync = "SYNC-ASST-1",
                billing_model = "Fixed",
                project_type = "Dev",
            },
        });
        Assert.Equal(HttpStatusCode.OK, projectSubmit.Status);
        var projectOp = projectSubmit.Data.GetProperty("data").GetProperty("operation_id").GetString();
        Assert.Equal(1, await host.CountProjectsAsync());

        var projectConfirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = projectOp,
        });
        Assert.Equal(HttpStatusCode.OK, projectConfirm.Status);
        Assert.Equal(2, await host.CountProjectsAsync());
        Assert.Equal("Assistant Project", projectConfirm.Data.GetProperty("data").GetProperty("project_name").GetString());

        using (var scope = host.Factory.Services.CreateScope())
        {
            var access = scope.ServiceProvider.GetRequiredService<IAccessScope>();
            await access.LoadAsync(host.CreatorId);
            var projects = scope.ServiceProvider.GetRequiredService<IProjectService>();
            var direct = await projects.CreateProjectAsync(new CreateProjectRequest(
                "Acme", "Direct Project", "Cust", "SYNC-ASST-2", "Fixed", "Dev"), host.CreatorId.ToString());
            Assert.Equal("Direct Project", direct.ProjectName);
            Assert.Equal("Acme", direct.AccountName);
            Assert.Equal("Cust", direct.CustomerName);
        }

        var issueSubmit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateIssue,
                bug_name = "Broken filter",
                project_id = host.ProjectId,
            },
        });
        var issueOp = issueSubmit.Data.GetProperty("data").GetProperty("operation_id").GetString();
        Assert.Equal(0, await host.CountIssuesAsync());
        var issueConfirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = issueOp,
        });
        Assert.Equal(HttpStatusCode.OK, issueConfirm.Status);
        Assert.Equal(1, await host.CountIssuesAsync());
        Assert.Equal("Broken filter", issueConfirm.Data.GetProperty("data").GetProperty("bug_name").GetString());
        Assert.Equal(host.ProjectId, issueConfirm.Data.GetProperty("data").GetProperty("project_id").GetInt32());

        using (var scope = host.Factory.Services.CreateScope())
        {
            var access = scope.ServiceProvider.GetRequiredService<IAccessScope>();
            await access.LoadAsync(host.CreatorId);
            var issues = scope.ServiceProvider.GetRequiredService<IIssueService>();
            var direct = await issues.CreateIssueAsync(new CreateIssueRequest("Direct issue", host.ProjectId), host.CreatorId.ToString());
            Assert.Equal("Direct issue", direct.BugName);
            Assert.Equal(host.ProjectId, direct.ProjectId);
        }

        var milestoneSubmit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = new
            {
                form_type = AppConstants.AssistantFormCreateMilestone,
                milestone_name = "M1",
                project_id = host.ProjectId,
            },
        });
        var milestoneOp = milestoneSubmit.Data.GetProperty("data").GetProperty("operation_id").GetString();
        Assert.Equal(0, await host.CountMilestonesAsync());
        var milestoneConfirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = milestoneOp,
        });
        Assert.Equal(HttpStatusCode.OK, milestoneConfirm.Status);
        Assert.Equal(1, await host.CountMilestonesAsync());
        Assert.Equal("M1", milestoneConfirm.Data.GetProperty("data").GetProperty("milestone_name").GetString());

        using (var scope = host.Factory.Services.CreateScope())
        {
            var access = scope.ServiceProvider.GetRequiredService<IAccessScope>();
            await access.LoadAsync(host.CreatorId);
            var milestones = scope.ServiceProvider.GetRequiredService<IMilestoneService>();
            var direct = await milestones.CreateMilestoneAsync(new CreateMilestoneRequest("Direct M", host.ProjectId), host.CreatorId.ToString());
            Assert.Equal("Direct M", direct.MilestoneName);
            Assert.Equal(host.ProjectId, direct.ProjectId);
        }
    }

    [Theory]
    [InlineData(AppConstants.AssistantFormCreateProject)]
    [InlineData(AppConstants.AssistantFormCreateIssue)]
    [InlineData(AppConstants.AssistantFormCreateMilestone)]
    public async Task Project_issue_and_milestone_forms_are_forbidden_without_create_permission(string formType)
    {
        await using var host = await Host.StartAsync();
        var form = await host.RequestFormAsync(host.Viewer, formType);
        Assert.Equal(HttpStatusCode.Forbidden, form.Status);
        Assert.Equal(AppConstants.AssistantFormPermissionMessage, form.Error.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData(AppConstants.AssistantFormCreateProject, AppConstants.PermProjectCreate)]
    [InlineData(AppConstants.AssistantFormCreateIssue, AppConstants.PermIssueCreate)]
    [InlineData(AppConstants.AssistantFormCreateMilestone, AppConstants.PermMilestoneCreate)]
    public async Task Confirm_is_forbidden_when_the_matching_create_permission_is_removed(string formType, string permission)
    {
        await using var host = await Host.StartAsync();
        object formData = formType switch
        {
            AppConstants.AssistantFormCreateProject => new
            {
                form_type = formType,
                account_name = "Acme",
                project_name = "Lose Perm",
                customer_name = "Cust",
                project_id_sync = "SYNC-LOSE",
                billing_model = "Fixed",
                project_type = "Dev",
            },
            AppConstants.AssistantFormCreateIssue => new
            {
                form_type = formType,
                bug_name = "Lose Perm Issue",
                project_id = host.ProjectId,
            },
            _ => new
            {
                form_type = formType,
                milestone_name = "Lose Perm Milestone",
                project_id = host.ProjectId,
            },
        };

        var submit = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionSubmitForm,
            form_data = formData,
        });
        Assert.Equal(HttpStatusCode.OK, submit.Status);
        var operationId = submit.Data.GetProperty("data").GetProperty("operation_id").GetString();

        await host.StripPermissionAsync(permission);

        var confirm = await host.PostAsync(host.Creator, new
        {
            action = AppConstants.AssistantActionConfirm,
            operation_id = operationId,
        });
        Assert.Equal(HttpStatusCode.Forbidden, confirm.Status);
        Assert.Equal(AppConstants.AssistantConfirmForbiddenMessage, confirm.Error.GetProperty("message").GetString());
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required FakeLlmClient Llm { get; init; }
        public required string Creator { get; init; }
        public required string Viewer { get; init; }
        public required int CreatorRoleId { get; init; }
        public required int CreatorId { get; init; }
        public required int ProjectId { get; init; }
        public required string CreatorPermissions { get; init; }

        public static async Task<Host> StartAsync()
        {
            var llm = new FakeLlmClient();
            var dbName = Guid.NewGuid().ToString();
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused;",
                    ["Assistant:Enabled"] = "true",
                    ["Assistant:Nvidia:ApiKey"] = "from-config",
                }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll(typeof(IDbContextOptionsConfiguration<ApplicationDbContext>));
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
                    services.RemoveAll<ILlmClient>();
                    services.AddSingleton<ILlmClient>(llm);
                });
            });

            string creator;
            string viewer;
            int creatorRoleId;
            int creatorId;
            int projectId;
            string creatorPermissions;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");

                creatorPermissions =
                    "{\"" + AppConstants.PermAssistantUse + "\":true,\"" +
                    AppConstants.PermTaskCreate + "\":true,\"" +
                    AppConstants.PermTaskListCreate + "\":true,\"" +
                    AppConstants.PermProjectCreate + "\":true,\"" +
                    AppConstants.PermIssueCreate + "\":true,\"" +
                    AppConstants.PermMilestoneCreate + "\":true,\"" +
                    AppConstants.PermProjectView + "\":true,\"" +
                    AppConstants.PermTaskView + "\":true,\"" +
                    AppConstants.PermIssueView + "\":true,\"" +
                    AppConstants.PermMilestoneView + "\":true}";
                var canCreate = new Role
                {
                    Name = "AssistantCreators",
                    Description = "x",
                    Permissions = creatorPermissions,
                };
                var canView = new Role
                {
                    Name = "AssistantViewers",
                    Description = "x",
                    Permissions =
                        "{\"" + AppConstants.PermAssistantUse + "\":true,\"" +
                        AppConstants.PermProjectView + "\":true,\"" +
                        AppConstants.PermTaskView + "\":true,\"" +
                        AppConstants.PermIssueView + "\":true,\"" +
                        AppConstants.PermMilestoneView + "\":true}",
                };
                db.Roles.AddRange(canCreate, canView);
                await db.SaveChangesAsync();

                var creatorUser = TestSupport.NewUser("creator@flow.test", canCreate.Id, active.Id);
                var viewerUser = TestSupport.NewUser("viewer@flow.test", canView.Id, active.Id);
                db.Users.AddRange(creatorUser, viewerUser);
                await db.SaveChangesAsync();

                var project = TestSupport.NewProject("Flow Project", creatorUser.Id);
                db.Projects.Add(project);
                await db.SaveChangesAsync();
                db.ProjectMembers.Add(new ProjectMember { ProjectId = project.Id, UserId = creatorUser.Id });
                await db.SaveChangesAsync();

                creator = tokens.GenerateAccessToken(creatorUser);
                viewer = tokens.GenerateAccessToken(viewerUser);
                creatorRoleId = canCreate.Id;
                creatorId = creatorUser.Id;
                projectId = project.Id;
            }

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                Llm = llm,
                Creator = creator,
                Viewer = viewer,
                CreatorRoleId = creatorRoleId,
                CreatorId = creatorId,
                ProjectId = projectId,
                CreatorPermissions = creatorPermissions,
            };
        }

        public async Task<ChatBody> PostAsync(string token, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assistant/chat")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("error", out var error))
                return new ChatBody(response.StatusCode, text, default, error.Clone());
            return new ChatBody(response.StatusCode, text, doc.RootElement.GetProperty("data").Clone(), default);
        }

        public Task<ChatBody> RequestFormAsync(string token, string formType)
        {
            Llm.Enqueue(new LlmResult
            {
                ToolCalls =
                [
                    new LlmToolCall
                    {
                        Id = "form-" + formType,
                        Name = AppConstants.AssistantToolRequestForm,
                        ArgumentsJson = "{\"form_type\":\"" + formType + "\"}",
                    },
                ],
            });
            return PostAsync(token, new { message = "open " + formType });
        }

        public async Task StripCreatePermissionsAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var role = await db.Roles.SingleAsync(r => r.Id == CreatorRoleId);
            role.Permissions =
                "{\"" + AppConstants.PermAssistantUse + "\":true,\"" +
                AppConstants.PermProjectView + "\":true,\"" +
                AppConstants.PermTaskView + "\":true}";
            await db.SaveChangesAsync();
        }

        public async Task StripPermissionAsync(string permission)
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var role = await db.Roles.SingleAsync(r => r.Id == CreatorRoleId);
            role.Permissions = CreatorPermissions.Replace("\"" + permission + "\":true,", "", StringComparison.Ordinal);
            await db.SaveChangesAsync();
        }

        public async Task ExpirePendingAsync(int operationId)
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var pending = await db.AssistantPendingOperations.SingleAsync(o => o.Id == operationId);
            pending.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        public async Task<int> CountTasksAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Tasks.CountAsync();
        }

        public async Task<int> CountTaskListsAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.TaskLists.CountAsync();
        }

        public async Task<int> CountPendingAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.AssistantPendingOperations.CountAsync();
        }

        public async Task<int> CountProjectsAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Projects.CountAsync();
        }

        public async Task<int> CountIssuesAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Issues.CountAsync();
        }

        public async Task<int> CountMilestonesAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Milestones.CountAsync();
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Factory.DisposeAsync();
        }
    }

    private sealed record ChatBody(HttpStatusCode Status, string Body, JsonElement Data, JsonElement Error);
}
