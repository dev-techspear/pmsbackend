using System.Text.RegularExpressions;
using PMS.Domain.Constants;

namespace PMS.Application.Common;

/// <summary>Strips API keys and bearer tokens from text before it is stored or shown.</summary>
public static partial class AssistantSecretRedactor
{
    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtLike();

    public static string Redact(string? content, string? apiKey)
    {
        if (string.IsNullOrEmpty(content)) return content ?? "";
        var text = content;
        if (!string.IsNullOrEmpty(apiKey) && apiKey.Length >= 8)
            text = text.Replace(apiKey, AppConstants.AssistantRedactedPlaceholder, StringComparison.Ordinal);
        text = BearerToken().Replace(text, AppConstants.AssistantLlmAuthScheme + " " + AppConstants.AssistantRedactedPlaceholder);
        text = JwtLike().Replace(text, AppConstants.AssistantRedactedPlaceholder);
        return text;
    }
}
