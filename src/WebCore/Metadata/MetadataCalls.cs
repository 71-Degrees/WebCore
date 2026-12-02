/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using Microsoft.Extensions.Logging;

namespace WebCore.Metadata;

/// <summary>
/// The network guard every metadata client shares, so one place knows it: a failed call answers Failed and a timeout while the caller still waits answers Busy,
/// each logged once. The clients never throw for a network failure; a cancellation the caller asked for still throws.
/// </summary>
internal static class MetadataCalls
{
    public static async Task<MetadataResult<T>> GuardAsync<T>(Func<Task<MetadataResult<T>>> call, ILogger logger, string service, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(logger);
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "A {Service} call failed", service);
            return new MetadataResult<T>(MetadataStatus.Failed);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // A timeout arrives as a cancellation while the caller is still live: the service is slow, so the caller is told to try later.
            logger.LogWarning(ex, "A {Service} call timed out; it is tried again later", service);
            return new MetadataResult<T>(MetadataStatus.Busy);
        }
    }
}
