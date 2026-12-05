namespace PMS.Application.Services.Assistant.Tools;

[Flags]
public enum AssistantFilter
{
    None = 0,
    Name = 1,
    PublicId = 2,
    Status = 4,
    Priority = 8,
    Person = 16,
}
