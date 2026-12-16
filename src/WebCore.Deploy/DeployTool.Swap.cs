/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy;

// Deployment slots: a target with "previewSlot" in deploy.json ships to that slot first, so the owner can look at the new build beside the live one.
// 'swap' then exchanges the slot and production (an Azure slot swap); 'rollback' swaps back while the slot still holds the previous live build.
internal static partial class DeployTool
{
    /// <summary>The target a command works on when it addresses the preview slot instead of the live site. Its name is the live name with the slot appended ("prod-preview"),
    /// so the release tag, IndexNow and the uptime-alert quieting (all keyed on the name "prod") stay off a slot upload, and the slot's build is recorded in the deploy state under its own name.</summary>
    internal static (string Name, Target Target, Options Options) SlotTargetOf((string Name, Target Target, Options Options) t) =>
        (t.Name + "-" + t.Target.PreviewSlot, t.Target.PreviewTarget(), t.Options);

    /// <summary>The slot a deploy goes to first, or null when it goes straight to the live site: no previewSlot, or <c>--no-slot</c>.</summary>
    private static (string Name, Target Target, Options Options)? PreviewSlotTarget((string Name, Target Target, Options Options) t) =>
        string.IsNullOrWhiteSpace(t.Target.PreviewSlot) || t.Options.Flag("--no-slot") ? null : SlotTargetOf(t);

    /// <summary>The flag that confirms a command on a preview-slot target may change the live site.</summary>
    private const string LiveFlag = "--live";

    /// <summary>Why a command would change the live site of a preview-slot target without <c>--live</c>, or null when it may run. The slot itself is never refused: a slot upload is safe by design.</summary>
    internal static string? LiveRefusal((string Name, Target Target, Options Options) t, string action) =>
        string.IsNullOrWhiteSpace(t.Target.PreviewSlot) || t.Options.Flag(LiveFlag)
            ? null
            : $"'{action}' changes the LIVE SITE ({t.Target.Url}). Run it only on the owner's word, and add {LiveFlag} to confirm.";

    /// <summary>Says first which site a command on a preview-slot target touches, so the live site is never mistaken for the slot. Other targets print nothing.</summary>
    private static void PrintTargetBanner((string Name, Target Target, Options Options) original, (string Name, Target Target, Options Options) actual)
    {
        if (string.IsNullOrWhiteSpace(original.Target.PreviewSlot))
        {
            return;
        }

        Console.WriteLine(actual.Target.Slot is { } slot
            ? $"=== PREVIEW SLOT ({slot}) - the live site is untouched: {actual.Target.Url} ==="
            : $"=== LIVE SITE: {actual.Target.Url} ===");
    }

    private static Task<int> SwapCommandAsync(Options options) => SwapAsync(options.Target("swap"), isRollback: false);

    /// <summary>Makes the slot's build live: checks both builds, waits for a quiet site, swaps, reads the new build back, and records it.</summary>
    private static async Task<int> SwapAsync((string Name, Target Target, Options Options) t, bool isRollback)
    {
        if (string.IsNullOrWhiteSpace(t.Target.PreviewSlot))
        {
            return Fail($"The '{t.Name}' target has no previewSlot in deploy/deploy.json, so there is no slot to swap.");
        }

        if (LiveRefusal(t, isRollback ? "rollback" : "swap") is { } refusal)
        {
            return Fail(refusal);
        }

        PrintTargetBanner(t, t);
        var preview = SlotTargetOf(t);
        var slot = t.Target.PreviewSlot;
        var incoming = await GetVersionAsync(preview.Target.Url);
        if (incoming is null)
        {
            return Fail($"The {slot} slot does not answer at {preview.Target.Url}; nothing to swap.");
        }

        var outgoing = await GetVersionAsync(t.Target.Url);
        if (incoming == outgoing)
        {
            return Fail($"The {slot} slot runs the live build already ({incoming}); nothing to swap.");
        }

        Console.WriteLine($"Swapping: {incoming} ({slot} slot) goes live; {outgoing ?? "(unreachable)"} moves to the {slot} slot.");

        // Never swap under a live game: the swap restarts the site like a deploy does.
        if (!await WaitUntilSafeAsync(t, t.Options))
        {
            return 3;
        }

        if (t.Options.Flag("--whatif"))
        {
            Console.WriteLine("--whatif: nothing changed.");
            return 0;
        }

        return await QuietAroundAsync(t.Name, t.Target, t.Options, () => SwapCoreAsync(t, preview, incoming, isRollback));
    }

    /// <summary>The Azure swap itself, then the read-back of the new live build, the state record and the after-deploy checks. Exit codes: 4 the swap failed, 5 the site did not report the build.</summary>
    private static async Task<int> SwapCoreAsync((string Name, Target Target, Options Options) t, (string Name, Target Target, Options Options) preview, string incoming, bool isRollback)
    {
        var slot = t.Target.PreviewSlot;
        var (code, output) = Run("cmd", $"/c az webapp deployment slot swap --name {t.Target.App} --resource-group {t.Target.Group} --slot {slot} --target-slot production");
        if (code != 0)
        {
            Console.Error.WriteLine("az could not swap the slots: " + output.Trim());
            return 4;
        }

        if (!await WaitForBuildAsync(t.Target, incoming))
        {
            Console.Error.WriteLine($"The swap finished but {t.Target.Url} did not report {incoming} within 5 minutes. 'swap {t.Name}' again swaps back.");
            return 5;
        }

        var state = LoadState();
        SwapState(state, t.Name, preview.Name, incoming, DateTimeOffset.UtcNow);
        SaveState(state);
        await AfterDeployAsync(t, incoming, isRollback);
        return 0;
    }

    /// <summary>Records a swap: the slot's build is now the live one, and the build that was live moves to the slot (and becomes the previous build, for rollback). With nothing
    /// recorded as live, the slot has no build on record any more.</summary>
    internal static void SwapState(DeployState state, string live, string preview, string incomingVersion, DateTimeOffset now)
    {
        // A slot filled from another machine has no record here: its build is then known by version only, with no zip to roll back to.
        var incoming = state.Current.TryGetValue(preview, out var onSlot) && onSlot.Version == incomingVersion
            ? onSlot with { At = now }
            : new DeployedBuild(incomingVersion, string.Empty, now);
        if (state.Current.TryGetValue(live, out var wasLive))
        {
            state.Previous[live] = wasLive;
            state.Current[preview] = wasLive;
        }
        else
        {
            state.Current.Remove(preview);
        }

        state.Current[live] = incoming;
    }

    /// <summary>Rollback for a target with a previewSlot: swaps back, but only while the slot still holds the previous live build (a later deploy to the slot would have replaced it).</summary>
    private static async Task<int> RollbackBySwapAsync((string Name, Target Target, Options Options) t)
    {
        var slot = t.Target.PreviewSlot;
        var preview = SlotTargetOf(t);
        var previous = LoadState().Previous.GetValueOrDefault(t.Name);
        var slotVersion = await GetVersionAsync(preview.Target.Url);
        if (previous is not null && previous.Version == slotVersion)
        {
            Console.WriteLine($"The {slot} slot still holds {slotVersion}, the previous live build: swapping back.");
            return await SwapAsync(t, isRollback: true);
        }

        return Fail($"The {slot} slot runs {slotVersion ?? "(unreachable)"}, not the previous live build {previous?.Version ?? "(none recorded)"}. Pass --no-slot --live to upload the previous build straight to the live site.");
    }

    /// <summary>The one status line for the preview slot: what it runs now, and where it is.</summary>
    private static async Task PrintPreviewSlotAsync((string Name, Target Target, Options Options) t)
    {
        if (string.IsNullOrWhiteSpace(t.Target.PreviewSlot))
        {
            return;
        }

        var preview = SlotTargetOf(t);
        Console.WriteLine($"{t.Target.PreviewSlot} slot: {await GetVersionAsync(preview.Target.Url) ?? "(not answering)"} at {preview.Target.Url}");
    }
}
