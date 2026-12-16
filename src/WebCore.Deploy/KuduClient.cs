/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebCore.Deploy;

/// <summary>
/// Reads and writes files under an App Service's home folder through Kudu's VFS API. Paths are relative to the home folder (<c>site/native/...</c>). The token
/// goes only into the Authorization header: it is never written anywhere. <paramref name="scmHost"/> is the Kudu host (<c>app.scm.azurewebsites.net</c>, or the slot's).
/// </summary>
internal sealed class KuduClient(string scmHost, HttpClient http, string token)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _baseUrl = $"https://{scmHost}/api/vfs/";

    // Kudu's zip API is a separate base from the VFS one: a PUT here extracts a zip over a folder.
    private readonly string _zipUrl = $"https://{scmHost}/api/zip/";

    /// <summary>The size of a file on the server, or null when it is not there.</summary>
    public async Task<long?> SizeOfAsync(string homePath)
    {
        var (folder, name) = SplitPath(homePath);
        using var response = await http.SendAsync(Request(HttpMethod.Get, folder));
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Listing {folder} on the server failed: HTTP {(int)response.StatusCode}.");
        }

        var listing = await response.Content.ReadFromJsonAsync<List<KuduEntry>>(Json);
        return listing?.FirstOrDefault(e => e.Name == name)?.Size;
    }

    /// <summary>Uploads a local file to a path on the server, creating its folder first. Replaces any file already there.</summary>
    public async Task PutFileAsync(string homePath, string localPath)
    {
        await EnsureFolderAsync(SplitPath(homePath).Folder);

        using var content = new StreamContent(File.OpenRead(localPath));
        using var request = Request(HttpMethod.Put, homePath, content);
        request.Headers.IfMatch.Add(EntityTagHeaderValue.Any);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Uploading {homePath} to the server failed: HTTP {(int)response.StatusCode}.");
        }
    }

    /// <summary>Extracts a local zip over a folder on the server (homeFolder ends in '/', for example "site/wwwroot/"). Kudu's zip API overwrites what the zip holds and deletes nothing.</summary>
    public async Task ExtractZipAsync(string homeFolder, string zipPath)
    {
        using var content = new StreamContent(File.OpenRead(zipPath));
        using var request = Authorize(new HttpRequestMessage(HttpMethod.Put, _zipUrl + homeFolder) { Content = content });
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Extracting {zipPath} into {homeFolder} on the server failed: HTTP {(int)response.StatusCode}.");
        }
    }

    /// <summary>Deletes a file on the server. False when it was not there.</summary>
    public async Task<bool> DeleteIfPresentAsync(string homePath)
    {
        using var request = Request(HttpMethod.Delete, homePath);
        request.Headers.IfMatch.Add(EntityTagHeaderValue.Any);
        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        return response.IsSuccessStatusCode
            ? true
            : throw new InvalidOperationException($"Deleting {homePath} on the server failed: HTTP {(int)response.StatusCode}.");
    }

    // Creating a folder that already exists answers 409; both that and a success are fine.
    private async Task EnsureFolderAsync(string folder)
    {
        using var response = await http.SendAsync(Request(HttpMethod.Put, folder));
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Conflict)
        {
            throw new InvalidOperationException($"Creating the folder {folder} on the server failed: HTTP {(int)response.StatusCode}.");
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, HttpContent? content = null)
    {
        return Authorize(new HttpRequestMessage(method, _baseUrl + path) { Content = content });
    }

    private HttpRequestMessage Authorize(HttpRequestMessage request)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    /// <summary>Splits "site/native/abc/x.so" into the folder with its trailing slash ("site/native/abc/") and the file name.</summary>
    private static (string Folder, string Name) SplitPath(string homePath)
    {
        var slash = homePath.LastIndexOf('/');
        return (homePath[..(slash + 1)], homePath[(slash + 1)..]);
    }

    private sealed record KuduEntry(string Name, long Size);
}
