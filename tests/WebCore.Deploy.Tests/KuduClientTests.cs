/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Net;
using System.Text;

namespace WebCore.Deploy.Tests;

public sealed class KuduClientTests : IDisposable
{
    private const string Base = "https://shop.scm.azurewebsites.net/api/vfs/";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "webcore-kudu-" + Guid.NewGuid().ToString("N"));

    public KuduClientTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    private sealed record Sent(string Method, string Url, string? Authorization, bool IfMatchAny);

    /// <summary>A fake Kudu: answers each request with <paramref name="respond"/> and records what was sent.</summary>
    private sealed class FakeKudu(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Sent> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(new Sent(
                request.Method.Method,
                request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString(),
                request.Headers.IfMatch.Any(tag => tag.Tag == "*")));
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    [Fact]
    public async Task SizeOfAsyncReturnsTheSizeFromTheFolderListing()
    {
        var kudu = new FakeKudu(_ => Json("""[{"name":"libx.so","size":12,"mime":"application/octet-stream"},{"name":"other.so","size":3}]"""));
        using var http = new HttpClient(kudu);

        var size = await new KuduClient("shop.scm.azurewebsites.net", http, "tok").SizeOfAsync("site/native/abc/libx.so");

        Assert.Equal(12, size);
        Assert.Equal(Base + "site/native/abc/", kudu.Seen.Single().Url);
    }

    [Fact]
    public async Task SizeOfAsyncIsNullWhenTheFolderIsNotThere()
    {
        var kudu = new FakeKudu(_ => Status(HttpStatusCode.NotFound));
        using var http = new HttpClient(kudu);

        Assert.Null(await new KuduClient("shop.scm.azurewebsites.net", http, "tok").SizeOfAsync("site/native/abc/libx.so"));
    }

    [Fact]
    public async Task PutFileAsyncCreatesTheFolderThenUploadsTheFileWithTheTokenAndIfMatch()
    {
        var local = Path.Combine(_root, "libx.so");
        File.WriteAllBytes(local, [1, 2, 3]);
        var kudu = new FakeKudu(_ => Status(HttpStatusCode.Created));
        using var http = new HttpClient(kudu);

        await new KuduClient("shop.scm.azurewebsites.net", http, "tok").PutFileAsync("site/native/abc/libx.so", local);

        Assert.Collection(
            kudu.Seen,
            folder =>
            {
                Assert.Equal("PUT", folder.Method);
                Assert.Equal(Base + "site/native/abc/", folder.Url);
            },
            file =>
            {
                Assert.Equal("PUT", file.Method);
                Assert.Equal(Base + "site/native/abc/libx.so", file.Url);
                Assert.Equal("Bearer tok", file.Authorization);
                Assert.True(file.IfMatchAny);
            });
    }

    [Fact]
    public async Task PutFileAsyncAcceptsAFolderThatAlreadyExists()
    {
        var local = Path.Combine(_root, "libx.so");
        File.WriteAllBytes(local, [1]);
        var kudu = new FakeKudu(request => request.RequestUri!.AbsolutePath.EndsWith('/') ? Status(HttpStatusCode.Conflict) : Status(HttpStatusCode.OK));
        using var http = new HttpClient(kudu);

        await new KuduClient("shop.scm.azurewebsites.net", http, "tok").PutFileAsync("site/native/abc/libx.so", local);

        Assert.Equal(2, kudu.Seen.Count);
    }

    [Fact]
    public async Task ExtractZipAsyncPutsTheZipToTheZipApiWithTheToken()
    {
        var zip = Path.Combine(_root, "delta.zip");
        File.WriteAllBytes(zip, [1, 2, 3]);
        var kudu = new FakeKudu(_ => Status(HttpStatusCode.OK));
        using var http = new HttpClient(kudu);

        await new KuduClient("shop.scm.azurewebsites.net", http, "tok").ExtractZipAsync("site/wwwroot/", zip);

        Assert.Equal(new Sent("PUT", "https://shop.scm.azurewebsites.net/api/zip/site/wwwroot/", "Bearer tok", false), kudu.Seen.Single());
    }

    [Fact]
    public async Task ExtractZipAsyncThrowsWhenKuduRefuses()
    {
        var zip = Path.Combine(_root, "delta.zip");
        File.WriteAllBytes(zip, [1]);
        var kudu = new FakeKudu(_ => Status(HttpStatusCode.InternalServerError));
        using var http = new HttpClient(kudu);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new KuduClient("shop.scm.azurewebsites.net", http, "tok").ExtractZipAsync("site/wwwroot/", zip));

        Assert.Contains("500", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteIfPresentAsyncIsFalseWhenTheFileIsNotThere()
    {
        var kudu = new FakeKudu(_ => Status(HttpStatusCode.NotFound));
        using var http = new HttpClient(kudu);

        Assert.False(await new KuduClient("shop.scm.azurewebsites.net", http, "tok").DeleteIfPresentAsync("site/wwwroot/libx.so"));
    }

    [Fact]
    public async Task DeleteIfPresentAsyncIsTrueWhenTheFileWasRemoved()
    {
        var kudu = new FakeKudu(_ => Status(HttpStatusCode.OK));
        using var http = new HttpClient(kudu);

        Assert.True(await new KuduClient("shop.scm.azurewebsites.net", http, "tok").DeleteIfPresentAsync("site/wwwroot/libx.so"));
        Assert.Equal(new Sent("DELETE", Base + "site/wwwroot/libx.so", "Bearer tok", true), kudu.Seen.Single());
    }
}
