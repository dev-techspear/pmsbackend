using PMS.Domain.Constants;

namespace PMS.Application.Common;

/// <summary>
/// Bound from the Assistant configuration section. The API key is configuration only
/// (app settings or Key Vault); it is never hardcoded.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    public bool Enabled { get; set; }

    /// <summary>
    /// When true, DI registers a local scripted LLM instead of NVIDIA.
    /// For Development / E2E only — production must keep this false and use Key Vault for the API key.
    /// </summary>
    public bool UseFakeLlm { get; set; }

    public NvidiaOptions Nvidia { get; set; } = new();

    public sealed class NvidiaOptions
    {
        public string BaseUrl { get; set; } = "";
        public string Model { get; set; } = "";
        public string ApiKey { get; set; } = "";
        public int TimeoutSeconds { get; set; } = AppConstants.AssistantLlmTimeoutSeconds;
    }
}
