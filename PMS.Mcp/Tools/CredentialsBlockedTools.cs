using System.ComponentModel;
using ModelContextProtocol.Server;
using PMS.Domain.Constants;

namespace PMS.Mcp.Tools;

/// <summary>
/// Explicit refusal surface so credential data is never exposed through MCP.
/// Not registered as a usable credentials tool — kept internal for tests via constant message only.
/// </summary>
public static class CredentialsBlocked
{
    public static string Message => AppConstants.McpCredentialsUnreachableMessage;
}
