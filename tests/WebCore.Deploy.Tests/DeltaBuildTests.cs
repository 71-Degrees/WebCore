/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.IO.Compression;

namespace WebCore.Deploy.Tests;

public sealed class DeltaBuildTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "webcore-delta-" + Guid.NewGuid().ToString("N"));

    public DeltaBuildTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Zips a set of files (name, text) into a new zip named after the given label.</summary>
    private string Zip(string label, params (string Name, string Text)[] files)
    {
        var folder = Path.Combine(_root, label);
        Directory.CreateDirectory(folder);
        foreach (var (name, text) in files)
        {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        var zip = Path.Combine(_root, label + ".zip");
        ZipFile.CreateFromDirectory(folder, zip);
        return zip;
    }

    [Fact]
    public void AChangedFileAndANewFileAreListedAndAnUnchangedOneIsNot()
    {
        var previous = Zip("before", ("app.dll", "one"), ("same.txt", "kept"));
        var current = Zip("after", ("app.dll", "two"), ("same.txt", "kept"), ("new/added.txt", "fresh"));

        var plan = DeltaBuild.Plan(previous, current);

        Assert.Null(plan.WhyNot);
        Assert.Equal(new[] { "app.dll", "new/added.txt" }, plan.Changed);
    }

    [Fact]
    public void AFileTheNewBuildRemovesGivesAReasonAndNoChanges()
    {
        var previous = Zip("before", ("app.dll", "one"), ("old.txt", "gone soon"));
        var current = Zip("after", ("app.dll", "two"));

        var plan = DeltaBuild.Plan(previous, current);

        Assert.Empty(plan.Changed);
        Assert.Contains("removes 1 file(s) (e.g. old.txt)", plan.WhyNot, StringComparison.Ordinal);
    }

    [Fact]
    public void IdenticalBuildsGiveAReasonAndNoChanges()
    {
        var previous = Zip("before", ("app.dll", "same"));
        var current = Zip("after", ("app.dll", "same"));

        var plan = DeltaBuild.Plan(previous, current);

        Assert.Empty(plan.Changed);
        Assert.Equal("nothing changed since the running build", plan.WhyNot);
    }

    [Fact]
    public void WriteHoldsExactlyTheListedEntriesWithTheSameBytes()
    {
        var current = Zip("after", ("app.dll", "two"), ("other.txt", "untouched"), ("sub/page.html", "<p>x</p>"));
        var delta = Path.Combine(_root, "delta.zip");
        File.WriteAllText(delta, "an earlier delta that must be replaced");

        DeltaBuild.Write(current, ["sub/page.html", "app.dll"], delta);

        using var archive = ZipFile.OpenRead(delta);
        Assert.Equal(new[] { "sub/page.html", "app.dll" }, archive.Entries.Select(e => e.FullName));
        Assert.Equal("<p>x</p>", ReadEntry(archive, "sub/page.html"));
        Assert.Equal("two", ReadEntry(archive, "app.dll"));
    }

    private static string ReadEntry(ZipArchive archive, string name)
    {
        using var reader = new StreamReader(archive.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }
}
