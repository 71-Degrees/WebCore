/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy;

// quick: for an app with no real users yet ("preLaunch": true). It builds without tests (the pre-push hook ran them), skips the host-load wait, perf and the full verify,
// and sends only the files that changed since the build the target is running. Anything that is not safe falls back to the normal whole-zip push.
internal static partial class DeployTool
{
    /// <summary>Null when the app may be deployed the quick way; otherwise the reason it may not.</summary>
    internal static string? QuickRefusal(DeployConfig config) =>
        config.PreLaunch
            ? null
            : "quick deploys are only for an app before launch, and deploy/deploy.json does not say \"preLaunch\": true. Use 'stage' and 'prod' (or 'prod --build'), or set \"preLaunch\": true while the app has no real users.";

    private static async Task<int> QuickDeployAsync(Options options)
    {
        if (QuickRefusal(Config) is { } refusal)
        {
            return Fail(refusal);
        }

        var name = options.Target("quick").Name;
        WarnIfNotPushed();
        // --build: prod builds the current commit instead of promoting what is on staging.
        var code = await DeployAsync(name, options.WithFlags("--build", "--skip-tests", "--no-load-check", "--no-perf", "--no-verify", "--quick"));
        if (code != 0)
        {
            return code;
        }

        return await QuickCheckAsync(name, Resolve(options, name).Target);
    }

    private static void WarnIfNotPushed()
    {
        var (_, output) = Run("git", "branch -r --contains HEAD", RepoRoot());
        if (string.IsNullOrWhiteSpace(output))
        {
            Console.WriteLine("WARNING: this commit is not on origin yet, so the pre-push check (the tests) has not run on it.");
        }
    }

    /// <summary>A short check of the live site: the health endpoint and the home page must both answer 200. Exit code 8 when they do not (or do not answer).</summary>
    private static async Task<int> QuickCheckAsync(string name, Target target)
    {
        try
        {
            var allOk = true;
            foreach (var path in new[] { Config.Endpoints.Health, "/" })
            {
                using var response = await Http.GetAsync(target.Url + path);
                var status = (int)response.StatusCode;
                Console.WriteLine($"Quick check: {path} {status}");
                allOk &= status == 200;
            }

            if (allOk)
            {
                return 0;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Quick check failed: {ex.Message}");
        }

        Console.Error.WriteLine($"Quick check failed. The full check is 'deploy verify {name}'.");
        return 8;
    }

    /// <summary>The path of a changed-files zip to push, or null for the whole zip. Null at once (no output) unless this is a quick deploy of a pre-launch app.</summary>
    private static async Task<string?> QuickDeltaAsync((string Name, Target Target, Options Options) t, DeployState state, string zip)
    {
        if (!t.Options.Flag("--quick") || !Config.PreLaunch)
        {
            return null;
        }

        if (!state.Current.TryGetValue(t.Name, out var running))
        {
            Console.WriteLine($"Quick: no build is recorded for {t.Name}, so the whole build goes.");
            return null;
        }

        if (!File.Exists(running.Zip))
        {
            Console.WriteLine($"Quick: the recorded build {running.Version} is no longer on disk ({running.Zip}), so the whole build goes.");
            return null;
        }

        var live = await GetVersionAsync(t.Target.Url);
        if (live != running.Version)
        {
            Console.WriteLine($"Quick: the live site runs {live ?? "(unknown)"} but the recorded build is {running.Version}, so the whole build goes.");
            return null;
        }

        var plan = DeltaBuild.Plan(running.Zip, zip);
        if (plan.WhyNot is { } why)
        {
            Console.WriteLine($"Quick: {why}, so the whole build goes.");
            return null;
        }

        var deltaZip = Path.Combine(StateDir(), "delta.zip");
        DeltaBuild.Write(zip, plan.Changed, deltaZip);
        Console.WriteLine($"Quick: sending {plan.Changed.Count} changed file(s), {new FileInfo(deltaZip).Length / 1048576.0:N1} MB instead of {new FileInfo(zip).Length / 1048576.0:N1} MB.");
        return deltaZip;
    }

    /// <summary>Overlays the changed files on the site through Kudu's zip API, then restarts the app. False when either step did not work.</summary>
    private static async Task<bool> PushDeltaAsync((string Name, Target Target, Options Options) t, string deltaZip)
    {
        try
        {
            var kudu = new KuduClient(t.Target.ScmHost, UploadHttp, AzureAccessToken());
            await kudu.ExtractZipAsync("site/wwwroot/", deltaZip);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            Console.WriteLine($"Quick: the changed-files push failed ({ex.Message}).");
            return false;
        }

        // The zip API only writes files: the running process keeps the old ones loaded until it restarts.
        var (code, output) = Run("cmd", $"/c az webapp restart --name {t.Target.App} --resource-group {t.Target.Group}{t.Target.SlotArgument}");
        if (code != 0)
        {
            Console.WriteLine("Quick: the restart after the changed-files push failed: " + output);
            return false;
        }

        return true;
    }
}
