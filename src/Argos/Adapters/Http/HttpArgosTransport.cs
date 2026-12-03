using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Argos.Domain.Resilience;
using Argos.Exceptions;
using Argos.Ports.Outbound;

namespace Argos.Adapters.Http;

/// <summary>
/// Default outbound transport adapter — wraps <see cref="HttpClient"/>,
/// applies the SDK's headers, runs the retry loop, and feeds
/// success / failure into the circuit breaker.
///
/// Pure HTTP concerns live here. Business rules around blocklists,
/// verdicts, etc. live in <c>Application/UseCases/*</c>.
/// </summary>
public sealed class HttpArgosTransport : IArgosTransport, IDisposable
{
    private readonly ArgosConfig _config;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly CircuitBreaker _breaker;
    private readonly RetryCalculator _retry;

    public HttpArgosTransport(ArgosConfig config, CircuitBreaker breaker, HttpClient? http = null)
    {
        _config = config;
        _breaker = breaker;
        _retry = new RetryCalculator(config);

        _http = http ?? new HttpClient();
        _ownsHttp = http == null;
        _http.BaseAddress = new Uri(_config.BaseUrl);
        _http.Timeout = _config.Timeout;
    }

    public async Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken ct = default)
    {
        if (_breaker.IsOpen())
            throw new ArgosCircuitOpenException();

        Exception? lastError = null;

        for (int attempt = 0; attempt <= _config.MaxRetries; attempt++)
        {
            HttpResponseMessage? res = null;
            try
            {
                using var req = BuildRequest(request);
                res = await _http.SendAsync(req, ct);
                var body = await res.Content.ReadAsStringAsync();
                var status = (int)res.StatusCode;

                if (status >= 200 && status < 300)
                {
                    _breaker.RecordSuccess();
                    return new TransportResponse(status, body);
                }

                if (status == 429)
                {
                    // A rate limit is a healthy server telling us to slow down;
                    // it is not an availability failure.
                    _breaker.RecordSuccess();
                    double retryAfter = 60.0;
                    if (res.Headers.TryGetValues("Retry-After", out var values) &&
                        double.TryParse(values.FirstOrDefault(), out var ra))
                        retryAfter = ra;
                    return new TransportResponse(status, body, retryAfter);
                }

                if (status >= 500)
                {
                    // 5xx is the only response class that counts against the
                    // circuit breaker and is retried.
                    _breaker.RecordFailure();
                    lastError = new ArgosException($"Server error: {status}", status, body);
                    if (attempt < _config.MaxRetries)
                    {
                        await Task.Delay(_retry.CalculateDelay(attempt + 1), ct);
                        continue;
                    }
                    return new TransportResponse(status, body);
                }

                // Other 4xx responses are caller/contract errors, not
                // infrastructure failures: surface them without retrying.
                return new TransportResponse(status, body);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                lastError = ex;
                _breaker.RecordFailure();
                if (attempt < _config.MaxRetries)
                {
                    await Task.Delay(_retry.CalculateDelay(attempt + 1), ct);
                    continue;
                }
                throw new ArgosException($"Request failed: {ex.Message}", innerException: ex);
            }
            finally
            {
                res?.Dispose();
            }
        }
        throw lastError ?? new ArgosException("Unknown error occurred");
    }

    private HttpRequestMessage BuildRequest(TransportRequest src)
    {
        var req = new HttpRequestMessage(src.Method, src.Endpoint);
        req.Headers.Add("X-API-Key", _config.ApiKey);
        req.Headers.Add("User-Agent", "Argos-DotNet-SDK/1.0.0");
        req.Headers.Add("X-Argos-Schema-Version", "2");
        if (!string.IsNullOrEmpty(_config.EnvironmentId))
            req.Headers.Add("X-Environment-ID", _config.EnvironmentId);

        if (src.ExtraHeaders != null)
            foreach (var kv in src.ExtraHeaders) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);

        if (src.Body != null)
        {
            var json = ArgosJsonSerializer.Serialize(src.Body);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return req;
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
