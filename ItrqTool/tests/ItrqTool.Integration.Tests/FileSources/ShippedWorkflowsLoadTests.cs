using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Presentation;

namespace ItrqTool.Integration.Tests.FileSources;

/// <summary>Every workflow file delivered with the application passes the loader's checks.</summary>
public sealed class ShippedWorkflowsLoadTests
{
    [Fact]
    public void AllShippedWorkflows_Load()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "workflows");
        var services = new ServiceCollection();
        services.AddItrqToolServices(folder, @"C:\data");
        using var sp = services.BuildServiceProvider();

        var result = sp.GetRequiredService<IWorkflowLoader>().LoadAll();

        result.Failures.Should().BeEmpty();
        result.Workflows.Should().HaveCount(Directory.GetFiles(folder, "*.json").Length).And.NotBeEmpty();
    }
}
