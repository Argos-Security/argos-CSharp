using System;
using System.Threading;

namespace Argos.Core;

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
        _timeout = timeout == TimeSpan.Zero ? TimeSpan.FromSeconds(60) : timeout;
    }

    public bool IsOpen()
    {
        lock (_lock)
        {
            if (!_circuitOpen)
            {
                return false;
            }

            var elapsed = DateTime.UtcNow - _lastFailureTime;
            if (elapsed > _timeout)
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

            if (_failureCount >= _threshold)
            {
                _circuitOpen = true;
            }
        }
    }
}
