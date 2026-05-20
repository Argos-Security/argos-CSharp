using System;

namespace Argos.Domain.Resilience;

/// <summary>
/// Pure state machine: counts consecutive failures, opens after
/// <c>threshold</c> hits, auto-closes after <c>timeout</c>.
/// </summary>
public class CircuitBreaker
{
    private readonly int _threshold;
    private readonly TimeSpan _timeout;
    private int _failureCount;
    private DateTime _lastFailureTime;
    private bool _circuitOpen;
    private readonly object _lock = new();

    public CircuitBreaker(int threshold, TimeSpan timeout)
    {
        _threshold = threshold <= 0 ? 5 : threshold;
        _timeout   = timeout == TimeSpan.Zero ? TimeSpan.FromSeconds(60) : timeout;
    }

    public bool IsOpen()
    {
        lock (_lock)
        {
            if (!_circuitOpen) return false;

            if (DateTime.UtcNow - _lastFailureTime > _timeout)
            {
                _circuitOpen = false;
                _failureCount = 0;
                return false;
            }
            return true;
        }
    }

    public void RecordSuccess()
    {
        lock (_lock)
        {
            _failureCount = 0;
            _circuitOpen = false;
        }
    }

    public void RecordFailure()
    {
        lock (_lock)
        {
            _failureCount++;
            _lastFailureTime = DateTime.UtcNow;
            if (_failureCount >= _threshold) _circuitOpen = true;
        }
    }
}
