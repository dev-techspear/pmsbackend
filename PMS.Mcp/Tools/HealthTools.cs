using System.ComponentModel;
using ModelContextProtocol.Server;
using PMS.Domain.Constants;

namespace PMS.Mcp.Tools;

[McpServerToolType]
public static class HealthTools
{
    [McpServerTool(Name = AppConstants.McpToolPing, ReadOnly = true, Destructive = false), Description(AppConstants.McpToolPingDescription)]
    public static string Ping() => AppConstants.McpToolPingResult;
}
