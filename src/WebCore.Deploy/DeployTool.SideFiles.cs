/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Diagnostics;
using WebCore.Operations;

namespace WebCore.Deploy;

// Side files: native libraries that never change are kept out of the zip and put on the server once, by content (see SideLoadedNativeFiles).
internal static partial class DeployTool
{
    // A 33 MB file over a slow line outlasts the 30 s client the other calls use.
    private static readonly HttpClient UploadHttp = new() { Timeout = TimeSpan.FromMinutes(20) };

    private static string SideCacheDir() => Path.Combine(StateDir(), "side");

    private static string AzureAccessToken()
    {
        var (code, output) = Run("cmd", "/c az account get-access-token --resource https://management.azure.com/ --query accessToken -o tsv");
        // Run returns stdout then stderr: the token is the first line, and anything az printed after it is not part of it.
        var token = output.Split('\n')[0].Trim();
        if (code != 0 || token.Length == 0)
        {
            throw new InvalidOperationException("Could not get an Azure access token for the deploy service: is 'az login' current?");
        }

        return token;
    }

    private static void KeepSideFilesOut(string publishDir)
    {
        if (Config.SideFiles.Length == 0)
        {
            return;
        }

        var cacheDir = SideCacheDir();
        foreach (var file in SideFiles.SplitOut(publishDir, Config.SideFiles, cacheDir))
        {
            var cached = new FileInfo(SideFiles.CachePath(cacheDir, file));
            Console.WriteLine($"Kept out of the zip (uploaded once, by content): {file.Name} ({cached.Length / 1048576.0:N1} MB)");
        }
    }

    /// <summary>Makes sure every side file in the build is on the server. Null when all is in place, 7 when one could not be put there.</summary>
    private static async Task<int?> EnsureSideFilesAsync((string Name, Target Target, Options Options) t, string zip)
    {
        var files = SideFiles.ReadFromZip(zip);
        if (files.Count == 0)
        {
            return null;
        }

        var cacheDir = SideCacheDir();
        try
        {
            var kudu = new KuduClient(t.Target.ScmHost, UploadHttp, AzureAccessToken());
            foreach (var file in files)
            {
                if (!await EnsureSideFileAsync(kudu, file, SideFiles.CachePath(cacheDir, file)))
                {
                    return 7;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            Console.Error.WriteLine("Side file upload failed: " + ex.Message);
            return 7;
        }
    }

    private static async Task<bool> EnsureSideFileAsync(KuduClient kudu, SideFile file, string local)
    {
        if (!File.Exists(local))
        {
            Console.Error.WriteLine($"Side file {file.Name} is not in the local cache ({local}): rebuild with --rebuild.");
            return false;
        }

        var size = new FileInfo(local).Length;
        if (await kudu.SizeOfAsync(file.HomePath) == size)
        {
            Console.WriteLine($"Side file {file.Name}: already on the server.");
            return true;
        }

        Console.WriteLine($"Side file {file.Name}: uploading {size / 1048576.0:N1} MB once (it changes only when its package does)...");
        var clock = Stopwatch.StartNew();
        await kudu.PutFileAsync(file.HomePath, local);
        Console.WriteLine($"Side file {file.Name}: uploaded in {clock.Elapsed.TotalSeconds:F0} s.");
        return true;
    }

    /// <summary>
    /// Removes the wwwroot copy a build from before sideFiles left behind: normal probing would find that stale copy before the side folder, so it must go. Runs after the new build
    /// answers and never fails the deploy.
    /// </summary>
    private static async Task RemoveStaleSideCopiesAsync((string Name, Target Target, Options Options) t, string zip)
    {
        var files = SideFiles.ReadFromZip(zip);
        if (files.Count == 0)
        {
            return;
        }

        try
        {
            var kudu = new KuduClient(t.Target.ScmHost, UploadHttp, AzureAccessToken());
            foreach (var file in files)
            {
                if (await kudu.DeleteIfPresentAsync("site/wwwroot/" + file.Name))
                {
                    Console.WriteLine($"Removed the old copy of {file.Name} from wwwroot; the site now loads it from /home/{file.HomePath}.");
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            Console.Error.WriteLine($"WARNING: could not remove the old copy of a side file from wwwroot ({ex.Message}). The deploy itself succeeded.");
        }
    }
}
