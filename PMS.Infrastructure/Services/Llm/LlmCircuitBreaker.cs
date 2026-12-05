using PMS.Domain.Constants;

namespace PMS.Infrastructure.Services.Llm;

/// <summary>
/// Opens after the configured number of failures inside the configured window, then stays open
/// for that same window. A success clears the failure count.
/// </summary>
public sealed class LlmCircuitBreaker
{
    private readonly Queue<DateTime> _failures = new();
    private readonly object _gate = new();
    private DateTime _openUntil = DateTime.MinValue;

    public bool IsOpen(DateTime utcNow)
    {
        lock (_gate)
        {
            return utcNow < _openUntil;
        }
    }

    public void RecordFailure(DateTime utcNow)
    {
        lock (_gate)
        {
            var window = TimeSpan.FromSeconds(AppConstants.AssistantLlmCircuitWindowSeconds);
            while (_failures.Count > 0 && utcNow - _failures.Peek() >= window)
                _failures.Dequeue();
            _failures.Enqueue(utcNow);
            if (_failures.Count >= AppConstants.AssistantLlmCircuitFailures)
            {
                _openUntil = utcNow.Add(window);
                _failures.Clear();
            }
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _failures.Clear();
            _openUntil = DateTime.MinValue;
        }
    }
}
