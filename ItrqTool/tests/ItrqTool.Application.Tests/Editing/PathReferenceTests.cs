using FluentAssertions;
using Xunit;
using ItrqTool.Application.Editing;

namespace ItrqTool.Application.Tests.Editing;

public sealed class PathReferenceTests
{
    [Fact]
    public void Absolute_StaysRelative_IsCombinedBlank_StaysBlank()
    {
        PathReference.Resolve(@"C:\a\b.json", @"D:\app").Should().Be(@"C:\a\b.json");
        PathReference.Resolve(@"configs\b.json", @"D:\app").Should().Be(@"D:\app\configs\b.json");
        PathReference.Resolve("  ", @"D:\app").Should().Be("  ");
    }

    [Fact]
    public void TryGetFullPath_IsNullForBlankAndInvalid()
    {
        PathReference.TryGetFullPath("", @"D:\app").Should().BeNull();
        PathReference.TryGetFullPath(new string('a', 40000), @"D:\app").Should().BeNull();
        PathReference.TryGetFullPath(@"x\..\y.json", @"D:\app").Should().Be(@"D:\app\y.json");
    }
}
