using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;

namespace ItrqTool.Infrastructure.Tests;

public sealed class TextFileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-textstore-tests", Guid.NewGuid().ToString("N"));
    private readonly TextFileStore _store = new();

    public TextFileStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Read_DetectsBomAndNewlineStyle()
    {
        var bom = Write("bom-crlf.json", [.. new byte[] { 0xEF, 0xBB, 0xBF }, .. Encoding.UTF8.GetBytes("{\r\n}")]);
        var plain = Write("lf.json", Encoding.UTF8.GetBytes("{\n}"));

        var a = _store.Read(bom).File!;
        var b = _store.Read(plain).File!;

        a.HasBom.Should().BeTrue();
        a.NewLine.Should().Be(NewLineStyle.CrLf);
        a.Text.Should().Be("{\r\n}");
        b.HasBom.Should().BeFalse();
        b.NewLine.Should().Be(NewLineStyle.Lf);
    }

    [Fact]
    public void Read_InvalidUtf8_IsAProblem()
    {
        var path = Write("bad.json", [0x7B, 0xFF, 0x7D]);

        var result = _store.Read(path);

        result.File.Should().BeNull();
        result.Problem.Should().Contain("not valid UTF-8");
    }

    [Fact]
    public void Read_MissingFile_IsAProblem()
    {
        var result = _store.Read(Path.Combine(_dir, "nope.json"));

        result.File.Should().BeNull();
        result.Problem.Should().Contain("does not exist");
    }

    [Fact]
    public void Write_KeepsBomAndConvertsNewlinesToTheFilesStyle()
    {
        var path = Write("a.json", [.. new byte[] { 0xEF, 0xBB, 0xBF }, .. Encoding.UTF8.GetBytes("{\r\n}")]);
        var file = _store.Read(path).File!;

        var result = _store.Write(path, "{\r\n  \"a\": 1\r\n}", file.HasBom, file.NewLine, file.Stamp, overwriteChanged: false);

        result.Status.Should().Be(TextFileWriteStatus.Saved);
        File.ReadAllBytes(path).Should().StartWith(new byte[] { 0xEF, 0xBB, 0xBF });
        File.ReadAllText(path).Should().Be("{\r\n  \"a\": 1\r\n}");
    }

    [Fact]
    public void Write_LfFile_StaysLfAndWithoutBom()
    {
        var path = Write("b.json", Encoding.UTF8.GetBytes("{}\n"));
        var file = _store.Read(path).File!;

        _store.Write(path, "{\r\n}\r\n", file.HasBom, file.NewLine, file.Stamp, overwriteChanged: false)
            .Status.Should().Be(TextFileWriteStatus.Saved);

        File.ReadAllBytes(path).Should().Equal(Encoding.UTF8.GetBytes("{\n}\n"));
    }

    [Fact]
    public void Write_LeavesNoTempFile_AndReturnsTheNewStamp()
    {
        var path = Write("c.json", Encoding.UTF8.GetBytes("{}"));
        var file = _store.Read(path).File!;

        var result = _store.Write(path, "[1]", false, NewLineStyle.Lf, file.Stamp, overwriteChanged: false);

        Directory.GetFiles(_dir).Should().ContainSingle().Which.Should().Be(path);
        result.Stamp!.Length.Should().Be(3);
        _store.Read(path).File!.Stamp.Should().Be(result.Stamp);
    }

    [Fact]
    public void Write_NewFile_IsCreated()
    {
        var path = Path.Combine(_dir, "new.json");

        _store.Write(path, "{}", false, NewLineStyle.Lf, null, overwriteChanged: false).Status.Should().Be(TextFileWriteStatus.Saved);

        File.ReadAllText(path).Should().Be("{}");
    }

    [Fact]
    public void Write_AfterAnExternalChange_ReportsChanged_AndWritesNothing_UnlessOverwriting()
    {
        var path = Write("d.json", Encoding.UTF8.GetBytes("{}"));
        var file = _store.Read(path).File!;
        File.WriteAllText(path, "{\"external\": true}");
        File.SetLastWriteTimeUtc(path, file.Stamp.LastWriteUtc.AddMinutes(5));

        var blocked = _store.Write(path, "[1]", false, NewLineStyle.Lf, file.Stamp, overwriteChanged: false);

        blocked.Status.Should().Be(TextFileWriteStatus.Changed);
        File.ReadAllText(path).Should().Be("{\"external\": true}");

        var forced = _store.Write(path, "[1]", false, NewLineStyle.Lf, file.Stamp, overwriteChanged: true);

        forced.Status.Should().Be(TextFileWriteStatus.Saved);
        File.ReadAllText(path).Should().Be("[1]");
    }

    [Fact]
    public void Write_ToAMissingFolder_Fails_WithAProblem()
    {
        var result = _store.Write(Path.Combine(_dir, "no-such", "x.json"), "{}", false, NewLineStyle.Lf, null, overwriteChanged: false);

        result.Status.Should().Be(TextFileWriteStatus.Failed);
        result.Problem.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Write_WithALoneSurrogate_Fails_AndLeavesTheFileUntouched()
    {
        var path = Write("s.json", Encoding.UTF8.GetBytes("[1]"));

        var result = _store.Write(path, "[\"a\uD800\"]", false, NewLineStyle.Lf, null, overwriteChanged: true);

        result.Status.Should().Be(TextFileWriteStatus.Failed);
        result.Problem.Should().Contain("surrogate");
        File.ReadAllText(path).Should().Be("[1]");
    }
}

public sealed class JsonWorkflowLoaderCheckTests : IDisposable
{
    private const string Root = @"C:\ItrqToolTestRoot";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-loadercheck-tests", Guid.NewGuid().ToString("N"));

    public JsonWorkflowLoaderCheckTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private JsonWorkflowLoader Loader() => new(_dir, Root, NullLogger<JsonWorkflowLoader>.Instance);

    [Fact]
    public void Check_ValidText_ReturnsNull()
    {
        Loader().Check("""{"hierarchicalPath": "wf1", "name": "WF", "tasks": []}""", "wf.json").Should().BeNull();
    }

    [Theory]
    [InlineData("""{"hierarchicalPath": "wf1", "name": "WF"}""")]
    [InlineData("""{"id": "old", "name": "WF", "tasks": []}""")]
    [InlineData("""{"hierarchicalPath": "a:b?", "name": "WF", "tasks": []}""")]
    [InlineData("""{"hierarchicalPath": "wf1", "name": "WF", "tasks": [{"id": "t", "type": "NoOp", "inputs": {"i": "bad"}, "outputs": {}}]}""")]
    [InlineData("""{"hierarchicalPath": "wf1", "name": "WF", "tasks": [{"id": "t", "type": "NoOp", "inputs": {"i": "t.out"}, "outputs": {}}]}""")]
    [InlineData("""{"hierarchicalPath": "wf1", "name": "WF", "tasks": [""")]
    [InlineData("""{"hierarchicalPath": "wf1", "name": "WF", "tasks": [{"id": "t", "type": "NoOp", "inputs": {}, "outputs": {"o": "..\\x.txt"}}]}""")]
    [InlineData("""{"hierarchicalPath": "wf1", "name": "WF", "tasks": [{"id": "t", "type": "NoOp", "inputs": {}, "outputs": {"o": "x.txt", "p": "X.txt"}}]}""")]
    public void Check_GivesTheSameMessageAsLoadAll(string json)
    {
        var path = Path.Combine(_dir, "wf.json");
        File.WriteAllText(path, json);

        var loaded = Loader().LoadAll();
        var message = Loader().Check(json, path);

        loaded.Failures.Should().ContainSingle();
        message.Should().Be(loaded.Failures[0].ErrorMessage);
    }

    [Fact]
    public void Check_TooLongResolvedPath_GivesTheSameMessageAsLoadAll()
    {
        var root = @"C:\" + new string('r', 230);
        var json = """{"hierarchicalPath": "wf1", "name": "WF", "tasks": []}""";
        var path = Path.Combine(_dir, "wf.json");
        File.WriteAllText(path, json);
        var loader = new JsonWorkflowLoader(_dir, root, NullLogger<JsonWorkflowLoader>.Instance);

        var message = loader.Check(json, path);

        message.Should().Contain("too long");
        message.Should().Be(loader.LoadAll().Failures.Single().ErrorMessage);
    }

    [Fact]
    public void LoadAll_SetsSourceFilePath()
    {
        var path = Path.Combine(_dir, "wf.json");
        File.WriteAllText(path, """{"hierarchicalPath": "wf1", "name": "WF", "tasks": []}""");

        Loader().LoadAll().Workflows.Single().SourceFilePath.Should().Be(path);
    }
}
