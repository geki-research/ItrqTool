using System.Text;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;

namespace ItrqTool.Infrastructure.Tests;

public sealed class TextFileStoreCreateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-textstore-create-tests", Guid.NewGuid().ToString("N"));
    private readonly TextFileStore _store = new();

    public TextFileStoreCreateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Create_WritesANewFile_AndReportsItsStamp()
    {
        var path = Path.Combine(_dir, "new.json");

        var result = _store.Create(path, "{\n}\n", hasBom: false, NewLineStyle.Lf);

        result.Status.Should().Be(TextFileWriteStatus.Saved);
        result.Stamp!.Length.Should().Be(new FileInfo(path).Length);
        File.ReadAllBytes(path).Should().Equal(Encoding.UTF8.GetBytes("{\n}\n"));
    }

    [Fact]
    public void Create_RefusesAnExistingFile_AndLeavesItAlone()
    {
        var path = Path.Combine(_dir, "exists.json");
        File.WriteAllText(path, "original");

        var result = _store.Create(path, "other", hasBom: false, NewLineStyle.Lf);

        result.Status.Should().Be(TextFileWriteStatus.Failed);
        result.Problem.Should().Contain("already exists");
        File.ReadAllText(path).Should().Be("original");
        Directory.GetFiles(_dir).Should().ContainSingle();
    }

    [Fact]
    public void Create_KeepsBomAndNewlineStyle()
    {
        var path = Path.Combine(_dir, "bom-crlf.json");

        _store.Create(path, "{\n  \"a\": 1\n}\n", hasBom: true, NewLineStyle.CrLf).Status.Should().Be(TextFileWriteStatus.Saved);

        var bytes = File.ReadAllBytes(path);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Should().Be("{\r\n  \"a\": 1\r\n}\r\n");
        var read = _store.Read(path).File!;
        read.HasBom.Should().BeTrue();
        read.NewLine.Should().Be(NewLineStyle.CrLf);
    }

    [Fact]
    public void Create_LeavesNoTempFile_OnSuccessOrFailure()
    {
        var ok = Path.Combine(_dir, "ok.json");
        var missingFolder = Path.Combine(_dir, "missing", "x.json");

        _store.Create(ok, "{}", false, NewLineStyle.Lf);
        _store.Create(ok, "{}", false, NewLineStyle.Lf);
        var failed = _store.Create(missingFolder, "{}", false, NewLineStyle.Lf);

        failed.Status.Should().Be(TextFileWriteStatus.Failed);
        Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Should().Equal(ok);
    }

    [Fact]
    public void Create_ReportsAnUnencodableText_AsAProblem()
    {
        var path = Path.Combine(_dir, "bad.json");

        var result = _store.Create(path, "\ud800", false, NewLineStyle.Lf);

        result.Status.Should().Be(TextFileWriteStatus.Failed);
        File.Exists(path).Should().BeFalse();
        Directory.GetFiles(_dir).Should().BeEmpty();
    }
}
