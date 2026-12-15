using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PropertyMaster.WebApi.Email
{
    public interface IOutboxEmailSender
    {
        /// <param name="idempotencyKey">
        /// Same key for every attempt at the same outbox row: if an earlier attempt reached Resend but its answer
        /// was lost (timeout, crash), Resend recognises the retry and does not send the email again.
        /// </param>
        /// <exception cref="EmailSendException">The send failed; its <see cref="EmailSendException.Kind"/> says whether to retry.</exception>
        Task SendHtmlAsync(string to, string subject, string htmlBody, string idempotencyKey, CancellationToken ct);
    }

    public enum EmailFailureKind
    {
        /// <summary>Network error, timeout or server error: retry with backoff.</summary>
        Transient,
        /// <summary>Resend is limiting the request rate: retry after a pause, without using up an attempt.</summary>
        RateLimited,
        /// <summary>The request itself is wrong (bad address, unverified sender domain, bad key...): retrying can't help.</summary>
        Permanent
    }

    public class EmailSendException : Exception
    {
        public EmailFailureKind Kind { get; }
        public TimeSpan? RetryAfter { get; }

        public EmailSendException(string message, EmailFailureKind kind, TimeSpan? retryAfter = null, Exception? inner = null)
            : base(message, inner)
        {
            Kind = kind;
            RetryAfter = retryAfter;
        }
    }

    /// <summary>
    /// Sends email through Resend's REST API (POST https://api.resend.com/emails).
    /// Uses plain HttpClient so the API needs no extra NuGet package.
    /// Config: Resend:ApiKey (secret), Email:From (sender address).
    /// </summary>
    public class ResendHttpEmailSender : IOutboxEmailSender
    {
        private readonly HttpClient _http;
        private readonly IConfiguration _config;
        private readonly ILogger<ResendHttpEmailSender> _logger;

        public ResendHttpEmailSender(HttpClient http, IConfiguration config, ILogger<ResendHttpEmailSender> logger)
        {
            _http = http;
            _config = config;
            _logger = logger;
        }

        public async Task SendHtmlAsync(string to, string subject, string htmlBody, string idempotencyKey, CancellationToken ct)
        {
            var apiKey = _config["Resend:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new EmailSendException("Missing Resend:ApiKey.", EmailFailureKind.Transient);
            }

            var from = _config["Email:From"];
            if (string.IsNullOrWhiteSpace(from))
            {
                from = EmailOutboxProcessor.ResendTestSender; // only allowed in Development (see EmailOutboxProcessor)
            }

            var payload = JsonSerializer.Serialize(new
            {
                from = $"Property Master <{from}>",
                to = new[] { to },
                subject,
                html = htmlBody
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, ct);
            }
            catch (HttpRequestException ex)
            {
                throw new EmailSendException($"Could not reach Resend: {ex.Message}", EmailFailureKind.Transient, inner: ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new EmailSendException("Resend did not answer in time.", EmailFailureKind.Transient, inner: ex);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(ct);
                    throw new EmailSendException(
                        $"Resend returned {(int)response.StatusCode}: {body}",
                        Classify(response.StatusCode, body),
                        RetryAfter(response));
                }
            }

            _logger.LogInformation("Email sent via Resend to {To} (subject '{Subject}')", to, subject);
        }

        /// <summary>Which failures are worth retrying (see https://resend.com/docs/api-reference/errors).</summary>
        public static EmailFailureKind Classify(HttpStatusCode status, string body)
        {
            var code = (int)status;
            if (code == 429) return EmailFailureKind.RateLimited;
            if (code >= 500 || code == 408) return EmailFailureKind.Transient;
            // 409 is either "the same key is still being processed" (retry later) or "same key, different
            // content" (never going to work).
            if (code == 409) return body.Contains("concurrent_idempotent_requests", StringComparison.OrdinalIgnoreCase)
                ? EmailFailureKind.Transient
                : EmailFailureKind.Permanent;
            return EmailFailureKind.Permanent;
        }

        private static TimeSpan? RetryAfter(HttpResponseMessage response)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter?.Delta is { } delta) return delta;
            if (retryAfter?.Date is { } date)
            {
                var wait = date - DateTimeOffset.UtcNow;
                return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
            }
            return null;
        }
    }
}
