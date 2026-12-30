using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Presentation;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Integration.Tests;

/// <summary>What the application checks before it opens its window: each problem is a message with the reason, not a crash.</summary>
public sealed class StartupSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ItrqTool-startup-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string SettingsPath => Path.Combine(_dir, "appsettings.json");

    private StartupSettings Load(string? json)
    {
        if (json is not null) File.WriteAllText(SettingsPath, json);
        return StartupSettings.Load(_dir);
    }

    private static string Settings(string root) =>
        $$"""{ "ItrqTool": { "WorkflowDataRoot": {{System.Text.Json.JsonSerializer.Serialize(root)}}, "LogsDirectory": "C:\\logs" } }""";

    [Fact]
    public void ValidFile_GivesTheFolders_AndCreatesTheDataFolder()
    {
        var root = Path.Combine(_dir, "Büro", "data");

        var settings = Load(Settings(root));

        settings.Should().Be(new StartupSettings(Path.Combine(_dir, "workflows"), root, @"C:\logs"));
        Directory.Exists(root).Should().BeTrue();
    }

    [Theory]
    [InlineData("""{ "ItrqTool": { "WorkflowDataRoot": "C:\Users" } }""")]
    [InlineData("""{ "ItrqTool": """)]
    public void InvalidJson_NamesTheFileAndTheMistake(string json)
    {
        var act = () => Load(json);

        act.Should().Throw<StartupException>().Which.Message.Should()
            .Contain(SettingsPath).And.Contain("LineNumber").And.Contain("start ItrqTool again");
    }

    [Fact]
    public void NotUtf8_IsRefused()
    {
        File.WriteAllText(SettingsPath, """{ "ItrqTool": { "WorkflowDataRoot": "C:\\Büro" } }""", System.Text.Encoding.Latin1);

        var act = () => StartupSettings.Load(_dir);

        act.Should().Throw<StartupException>().WithMessage("*is not saved as UTF-8*");
    }

    [Fact]
    public void DataFolderThatCannotBeCreated_NamesFolderAndSetting()
    {
        var free = Enumerable.Range('D', 23).Select(c => (char)c).Last(c => !Directory.Exists($@"{c}:\"));
        foreach (var root in new[] { $@"{free}:\ItrqTool", Path.Combine(SettingsPath, "below-a-file") })
        {
            var act = () => Load(Settings(root));

            act.Should().Throw<StartupException>().Which.Message.Should()
                .Contain(root).And.Contain("WorkflowDataRoot").And.Contain(SettingsPath);
        }
    }

    [Fact]
    public void MissingWorkflowsFolder_StillGivesAWindowContent_ThatNamesTheFolder()
    {
        var services = new ServiceCollection();
        services.AddItrqToolServices(Path.Combine(_dir, "workflows"), Path.Combine(_dir, "data"));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ShellViewModel>();

        provider.GetRequiredService<WorkflowListViewModel>().FailureSummary.Should().Contain(Path.Combine(_dir, "workflows"));
    }
}
