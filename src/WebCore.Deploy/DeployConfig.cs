/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Text.Json;

namespace WebCore.Deploy;

/// <summary>
/// A deployment target: the Azure app, where it lives, its public address, the environment variable holding its API key, and (optionally) its Log Analytics workspace.
/// <c>PreviewSlot</c> (deploy.json "previewSlot") names the deployment slot that deploys go to first; <c>Slot</c> is set only on a derived target that addresses a slot (null is the production slot).
/// </summary>
public sealed record Target(string App, string Group, string Url, string KeyEnv, string? Workspace = null, string? PreviewSlot = null, string? Slot = null)
{
    /// <summary>The Kudu (SCM) host of this app, or of its slot: where the file API and the zip API live.</summary>
    public string ScmHost => Slot is null ? $"{App}.scm.azurewebsites.net" : $"{App}-{Slot}.scm.azurewebsites.net";

    /// <summary>The role name App Service reports this target's telemetry under: the app's name, or the app's name and slot ("app-preview") for a slot.</summary>
    public string TelemetryRole => Slot is null ? App : $"{App}-{Slot}";

    /// <summary>The Azure CLI argument that addresses the slot, with its leading space; empty for the production slot.</summary>
    public string SlotArgument => Slot is null ? string.Empty : $" --slot {Slot}";

    /// <summary>This target addressed at its preview slot: the slot's own host name is its address, and the slot is no longer a preview of anything.</summary>
    public Target PreviewTarget() => this with { Slot = PreviewSlot, PreviewSlot = null, Url = $"https://{App}-{PreviewSlot}.azurewebsites.net" };
}

/// <summary>The addresses of the app's own endpoints the deploy tool talks to.</summary>
public sealed class EndpointSettings
{
    public string Version { get; init; } = "/version";

    public string Health { get; init; } = "/healthz";

    public string Status { get; init; } = "/api/admin/status";

    public string Maintenance { get; init; } = "/api/admin/maintenance";

    /// <summary>
    /// The app's endpoint that pauses its background jobs for a deploy (POST with a body of <c>{"minutes": n}</c>) and resumes them (DELETE). Key-gated with the same X-Api-Key as the other admin
    /// endpoints. Empty means the app has none, and the deploy skips the step.
    /// </summary>
    public string JobPause { get; init; } = string.Empty;
}

/// <summary>Where the public site's IndexNow key lives, so a production deploy can tell search engines what to re-crawl.</summary>
public sealed class IndexNowSettings
{
    public string AppSettings { get; init; } = string.Empty;

    public string Key { get; init; } = "Seo:IndexNowKey";
}

/// <summary>A page the verify step loads and judges: its status, text it must (or must not) contain, and a least size.</summary>
public sealed class PageCheck
{
    public string Path { get; init; } = "/";

    public string? Name { get; init; }

    public int Status { get; init; } = 200;

    public string[] Contains { get; init; } = Array.Empty<string>();

    public string[] NotContains { get; init; } = Array.Empty<string>();

    public int MinBytes { get; init; }
}

/// <summary>What the generic verify checks look at. The app's own special checks come in through <see cref="DeployExtensions"/>.</summary>
public sealed class VerifySettings
{
    /// <summary>The page checks, in order. The home page (<c>/</c>) is always loaded for the asset and header checks.</summary>
    public PageCheck[] Pages { get; init; } = Array.Empty<PageCheck>();

    /// <summary>Pages that must stay plain HTML with no live connection (each connection costs memory).</summary>
    public string[] StaticPages { get; init; } = Array.Empty<string>();

    /// <summary>Pages that must still render for a live connection, proving the marker check is not simply failing to find anything.</summary>
    public string[] InteractivePages { get; init; } = Array.Empty<string>();

    /// <summary>The text that appears in a page rendered for a live connection (Blazor Server marks it in a comment).</summary>
    public string InteractiveMarker { get; init; } = "\"type\":\"server\"";

    /// <summary>Pages a logged-out visitor must not be able to use: each redirects or shows a "Log in" prompt.</summary>
    public string[] ClosedPages { get; init; } = Array.Empty<string>();

    /// <summary>The WebSocket echo endpoint, if the app has one; checked through the site's own front end.</summary>
    public string? WebSocketPath { get; init; }

    /// <summary>Production must serve robots.txt, sitemap.xml and llms.txt; staging must keep crawlers out.</summary>
    public bool SeoFiles { get; init; } = true;
}

/// <summary>Quieting the "site is down" alert while a deploy restarts the site on purpose (an Azure Monitor alert processing rule that ends by itself).</summary>
public sealed class AlertQuietSettings
{
    /// <summary>The targets whose restarts are quieted (usually only production, which is the one with alerts).</summary>
    public string[] Targets { get; init; } = { "prod" };

    /// <summary>The names of the alert rules to mute (for example the availability alert).</summary>
    public string[] Rules { get; init; } = Array.Empty<string>();

    /// <summary>How long the quiet window is while the deploy runs; it ends by itself even if the tool dies.</summary>
    public int QuietMinutes { get; init; } = 25;

    /// <summary>Once the new build is steady, the window is cut to this many minutes: long enough for the availability samples that failed during the restart to leave the alert's evaluation window.</summary>
    public int SettleMinutes { get; init; } = 11;

    /// <summary>The processing rule's name. Default: &lt;app&gt;-deploy-quiet.</summary>
    public string? RuleName { get; init; }
}

/// <summary>An extra button on the one-click console: the deploy command it runs, and the question to ask first when it changes something live.</summary>
public sealed class ConsoleActionSettings
{
    public string Id { get; init; } = string.Empty;

    public string Group { get; init; } = "Other";

    public string Label { get; init; } = string.Empty;

    public string[] Args { get; init; } = Array.Empty<string>();

    public string? Confirm { get; init; }

    /// <summary>Make one button per target (stage, prod), filling {target} and {live} in the id, label, arguments and question.</summary>
    public string[] Targets { get; init; } = Array.Empty<string>();
}

/// <summary>The slow checks that run after a push instead of during it, on a separate copy of the code (see BackgroundCheck).</summary>
public sealed class BackgroundSettings
{
    /// <summary>Commands to run in the copy, in order, through cmd. Placeholders: {main} (the real working folder), {reports} (its reports folder), {commit}.</summary>
    public string[] Commands { get; init; } = Array.Empty<string>();

    /// <summary>A command run last, whatever the others did: it builds the report and shows it.</summary>
    public string? Report { get; init; }

    /// <summary>Environment variables for the commands (the same placeholders apply): for example where their outputs go.</summary>
    public Dictionary<string, string> Env { get; init; } = new();

    /// <summary>Folders linked from the working folder into the copy rather than copied (node_modules).</summary>
    public string[] Link { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Everything that differs from one app to the next, read from <c>deploy/deploy.json</c> in the repository being deployed. Only <c>app</c>, <c>webProject</c> and <c>targets</c> are needed;
/// the rest default to what a standard 71 Degrees web app does.
/// </summary>
public sealed class DeployConfig
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The app's name; also names the folder (<c>C:\71Degrees\deploy-state\&lt;App&gt;</c>, outside AppData) where builds and deploy state are kept.</summary>
    public string App { get; init; } = string.Empty;

    /// <summary>The web project's folder, relative to the repository root. It is published, and release-notes.json is written beside it.</summary>
    public string WebProject { get; init; } = string.Empty;

    public string Runtime { get; init; } = "win-x86";

    /// <summary>The test projects to run before a build. Default: every folder under tests/ that holds a project.</summary>
    public string[]? Tests { get; init; }

    /// <summary>A command (run from the repository root, exit code 0 = pass) that runs just the tests the change touches, in place of every test project. When set, the pre-push check runs it instead of building and running all of <see cref="Tests"/>; the full suite is left to the background run. Default: none, every test project runs.</summary>
    public string? ChangedTests { get; init; }

    /// <summary>True: a build (stage, prod --build, build) runs every project in <see cref="Tests"/> even when <see cref="ChangedTests"/> is set, so a deploy is of a commit whose whole suite passed. For an app with
    /// no background or nightly run to stand in for it. Default false: a build runs what the pre-push check runs.</summary>
    public bool BuildRunsAllTests { get; init; }

    /// <summary>True: the test projects run one after another instead of side by side. For an app whose browser tests time out when the unit projects load the
    /// machine at the same time (MyWave's journeys failed twice that way on 2026-11-13, and passed alone). Slower; default false.</summary>
    public bool TestsOneAtATime { get; init; }

    /// <summary>The site whose deploys are releases (tagged in git, grouped on the release-notes page): production, or staging for an app that has no production site.</summary>
    public string ReleaseTarget => Targets.ContainsKey("prod") || !Targets.ContainsKey("stage") ? "prod" : "stage";

    /// <summary>Whether a check runs only the <see cref="ChangedTests"/> command instead of every test project; <paramref name="forBuild"/> is true for the check before a build.</summary>
    public bool RunsChangedTestsOnly(bool forBuild) => !string.IsNullOrWhiteSpace(ChangedTests) && !(forBuild && BuildRunsAllTests);

    /// <summary>The projects compiled by the pre-push check (the web app, a worker). Default: just the web project.</summary>
    public string[]? Compile { get; init; }

    /// <summary>A command that lints the browser scripts (for example an eslint call), or empty for none. Switched off 2026-11-24: read only when WEBCORE_REPO_SCRIPTS=1
    /// (CodeQuality's machine-wide `scripts` lints every repo now).</summary>
    public string? ScriptLint { get; init; }

    /// <summary>A command that type-checks the browser scripts, or empty for none. Switched off 2026-11-24: read only when WEBCORE_REPO_SCRIPTS=1
    /// (CodeQuality's machine-wide `scripts` checks every repo now).</summary>
    public string? ScriptTypeCheck { get; init; }

    public IndexNowSettings? IndexNow { get; init; }

    public EndpointSettings Endpoints { get; init; } = new();

    public Dictionary<string, Target> Targets { get; init; } = new();

    /// <summary>The pages the perf command times.</summary>
    public string[] PerfPages { get; init; } = { "/", "/healthz" };

    /// <summary>False for an app with no live sessions (no games, no calls): deploys then need no status endpoint and never wait for anyone.</summary>
    public bool LiveSessions { get; init; } = true;

    /// <summary>True while the app has no real users: allows the <c>quick</c> command (build without tests, send only the changed files, short check). Default false, so a live app can never be
    /// deployed the quick way by accident. Turning it off is how an app goes live.</summary>
    public bool PreLaunch { get; init; }

    /// <summary>File names in the publish output's root that are kept out of the zip and uploaded once, by content, to the App Service (a native library that never changes). The app must call
    /// WebCore.Operations.SideLoadedNativeFiles.Enable() at startup. Empty for an app that ships everything in the zip.</summary>
    public string[] SideFiles { get; init; } = Array.Empty<string>();

    public VerifySettings Verify { get; init; } = new();

    /// <summary>Quiets the "site is down" alert during deploys and setting changes. Off when absent.</summary>
    public AlertQuietSettings? AlertQuiet { get; init; }

    /// <summary>Checks run after a push, away from the push (coverage, browser tests, the report). Off when absent.</summary>
    public BackgroundSettings? Background { get; init; }

    /// <summary>Extra console buttons, after the standard ones.</summary>
    public ConsoleActionSettings[] ConsoleActions { get; init; } = Array.Empty<ConsoleActionSettings>();

    public static string PathFor(string root) => Path.Combine(root, "deploy", "deploy.json");

    public static DeployConfig Load(string root)
    {
        var path = PathFor(root);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"No deploy settings: create {path} (see the WebCore README for the settings).");
        }

        var config = JsonSerializer.Deserialize<DeployConfig>(File.ReadAllText(path), Json) ?? new DeployConfig();
        return string.IsNullOrWhiteSpace(config.App) || string.IsNullOrWhiteSpace(config.WebProject)
            ? throw new InvalidOperationException($"{path} must set \"app\" and \"webProject\".")
            : config;
    }

    /// <summary>The test project folders to run: the configured ones, else every folder under tests/ with a project file.</summary>
    public IReadOnlyList<string> TestProjects(string root)
    {
        if (Tests is not null)
        {
            return Tests;
        }

        var folder = Path.Combine(root, "tests");
        return Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder).Where(d => Directory.EnumerateFiles(d, "*.csproj").Any()).Select(d => "tests/" + Path.GetFileName(d)).OrderBy(d => d, StringComparer.Ordinal).ToList()
            : Array.Empty<string>();
    }

    public IReadOnlyList<string> CompileProjects => Compile ?? new[] { WebProject };
}
