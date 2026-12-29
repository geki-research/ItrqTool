using System.Text;
using FluentAssertions;
using Xunit;

namespace ItrqTool.Domain.Tests;

public sealed class JsonTextFileTests : IDisposable
{
    private const string Text = "{ \"name\": \"Prüfung – é\" }\r\n";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ItrqTool-json-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    public static TheoryData<string, byte[]> Readable => new()
    {
        { "UTF-8", new UTF8Encoding(false).GetBytes(Text) },
        { "UTF-8 with mark", [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(Text)] },
        { "UTF-16", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Text)] },
        { "UTF-16 big endian", [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Text)] },
        { "UTF-32", [.. Encoding.UTF32.GetPreamble(), .. Encoding.UTF32.GetBytes(Text)] },
    };

    [Theory]
    [MemberData(nameof(Readable))]
    public async Task ReadsTheTextUnchanged(string encoding, byte[] bytes)
    {
        await File.WriteAllBytesAsync(_path, bytes);

        JsonTextFile.Read(_path).Should().Be(Text, encoding);
        (await JsonTextFile.ReadAsync(_path, CancellationToken.None)).Should().Be(Text, encoding);
    }

    [Fact]
    public void AnEmptyFileIsAnEmptyText()
    {
        File.WriteAllBytes(_path, []);
        JsonTextFile.Read(_path).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the mark alone doesn't make it UTF-8
    public async Task RefusesTheWindowsCodePage(bool withMark)
    {
        await File.WriteAllBytesAsync(_path, [.. withMark ? Encoding.UTF8.GetPreamble() : [], .. Encoding.Latin1.GetBytes("{ \"name\": \"Prüfung\" }")]);
        var message = $"The file '{_path}' is not saved as UTF-8. Save it as UTF-8 and try again.";

        FluentActions.Invoking(() => JsonTextFile.Read(_path)).Should().Throw<NotUtf8Exception>().WithMessage(message);
        await FluentActions.Awaiting(() => JsonTextFile.ReadAsync(_path, CancellationToken.None))
            .Should().ThrowAsync<NotUtf8Exception>().WithMessage(message);
    }
}
