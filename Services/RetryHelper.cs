// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System.Net;
using System.Net.Http.Headers;

namespace asaasinator.Services;

/// <summary>
/// Small Polly-style resilience helper: transient retry with exponential backoff + jitter
/// and Retry-After support. Kept dependency-free so the host stays easy to build.
/// </summary>
public static class RetryHelper
{
    private static readonly Random Jitter = new();

    public static async Task<T> RunAsync<T>(
        Func<Task<T>> action,
        int maxAttempts = 3,
        TimeSpan? baseDelay = null,
        Func<Exception, bool>? shouldRetry = null,
        Func<T, bool>? shouldRetryResult = null,
        Action<Exception, int>? onRetry = null,
        CancellationToken cancellationToken = default)
    {
        baseDelay ??= TimeSpan.FromMilliseconds(600);
        Exception? last = null;

        for (int attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                T result = await action().ConfigureAwait(false);
                if (shouldRetryResult is null || !shouldRetryResult(result)) return result;
                last = new InvalidOperationException("Transient response; retrying.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (shouldRetry is not null && !shouldRetry(ex)) throw;
            }

            if (attempt == maxAttempts) break;

            TimeSpan delay = NextDelay(attempt, baseDelay.Value);
            onRetry?.Invoke(last!, attempt);
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }

        throw last ?? new InvalidOperationException("Retry loop ended unexpectedly.");
    }

    public static bool IsTransientHttp(Exception ex) => ex switch
    {
        HttpRequestException => true,
        TaskCanceledException => true,
        TimeoutException => true,
        _ => false
    };

    public static bool IsTransientResponse(HttpResponseMessage response) =>
        (int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests;

    public static TimeSpan ServerDelay(HttpResponseHeaders headers)
    {
        if (headers.RetryAfter is not null)
        {
            if (headers.RetryAfter.Delta is TimeSpan delta) return delta;
            if (headers.RetryAfter.Date is DateTimeOffset date)
            {
                TimeSpan until = date - DateTimeOffset.UtcNow;
                if (until > TimeSpan.Zero) return until;
            }
        }
        return TimeSpan.Zero;
    }

    private static TimeSpan NextDelay(int attempt, TimeSpan baseDelay)
    {
        double multiplier = Math.Pow(2, attempt - 1);
        double ms = baseDelay.TotalMilliseconds * multiplier;
        ms *= 0.75 + Jitter.NextDouble() * 0.5;
        return TimeSpan.FromMilliseconds(Math.Min(ms, 30_000));
    }
}
