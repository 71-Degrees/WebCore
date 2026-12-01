/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy;

internal static partial class DeployTool
{
    /// <summary>
    /// How long the app keeps its jobs paused when nobody resumes them. The app lifts the pause by itself after this, so a deploy that dies
    /// part-way never leaves the jobs off.
    /// </summary>
    private const int PauseMinutes = 45;

    /// <summary>Whether a push pauses the app's jobs: only when the app has the endpoint, and the run is neither a dry run nor opted out.</summary>
    internal static bool ShouldPause(string endpoint, bool whatIf, bool noJobPause) => !string.IsNullOrEmpty(endpoint) && !whatIf && !noJobPause;

    /// <summary>
    /// Pauses the app's background jobs while the action runs, so a one-core host is quieter during the upload and the restart. The pause is
    /// requested before the action and lifted after it, whatever it returned. A failed pause or resume is reported and never fails the deploy.
    /// </summary>
    internal static async Task<int> JobsPausedAroundAsync((string Name, Target Target, Options Options) t, Func<Task<int>> action)
    {
        if (!ShouldPause(Config.Endpoints.JobPause, t.Options.Flag("--whatif"), t.Options.Flag("--no-job-pause")))
        {
            return await action();
        }

        var url = t.Target.Url + Config.Endpoints.JobPause;
        if (await JobsRequestAsync(t, HttpMethod.Post, url, new { minutes = PauseMinutes }) is { } pauseFailure)
        {
            Console.WriteLine($"Jobs: could not pause them ({pauseFailure}); deploying anyway.");
            return await action();
        }

        Console.WriteLine($"Jobs: paused for the deploy (they resume by themselves in {PauseMinutes} min if this run stops).");
        try
        {
            return await action();
        }
        finally
        {
            await ResumeJobsAsync(t, url);
        }
    }

    private static async Task ResumeJobsAsync((string Name, Target Target, Options Options) t, string url)
    {
        var resumeFailure = await JobsRequestAsync(t, HttpMethod.Delete, url, body: null);
        Console.WriteLine(resumeFailure is null
            ? "Jobs: resumed."
            : $"Jobs: could not resume them ({resumeFailure}); they resume by themselves within {PauseMinutes} min.");
    }

    /// <summary>Sends one pause or resume request. Returns null when the app answered with success, otherwise the reason, for the console line.</summary>
    private static async Task<string?> JobsRequestAsync((string Name, Target Target, Options Options) t, HttpMethod method, string url, object? body)
    {
        try
        {
            using var response = await Http.SendAsync(Request(method, url, ApiKey(t), body));
            return response.IsSuccessStatusCode ? null : $"{(int)response.StatusCode} {response.ReasonPhrase}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            return ex.Message;
        }
    }
}
