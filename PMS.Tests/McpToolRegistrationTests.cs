using PMS.Mcp;
using PMS.Mcp.Tools;

namespace PMS.Tests;

/// <summary>Which tool classes the MCP server registers per environment.</summary>
public class McpToolRegistrationTests
{
    [Fact]
    public void Production_does_not_register_the_write_probe_test_tool()
    {
        Assert.DoesNotContain(typeof(WriteProbeTools), McpHostExtensions.ToolTypes(exposeTestTools: false));
    }

    [Fact]
    public void Non_production_registers_the_probe_so_the_write_limits_stay_testable()
    {
        Assert.Contains(typeof(WriteProbeTools), McpHostExtensions.ToolTypes(exposeTestTools: true));
    }

    [Fact]
    public void Every_other_tool_class_is_registered_in_both_modes()
    {
        var prod = McpHostExtensions.ToolTypes(false).ToHashSet();
        var all = McpHostExtensions.ToolTypes(true).ToHashSet();
        Assert.Equal(new HashSet<Type> { typeof(WriteProbeTools) }, all.Except(prod).ToHashSet());
    }
}
