using System.IO;
using ItrqTool.Domain;
using Microsoft.Extensions.Configuration;

namespace ItrqTool.Presentation;

/// <summary>The application can't start; the message tells the user why and what to correct.</summary>
public sealed class StartupException(string message, Exception inner) : Exception(message, inner);

/// <summary>What <c>appsettings.json</c> says, checked before the application starts.</summary>
public sealed record StartupSettings(string WorkflowsFolder, string WorkflowDataRoot, string LogsDirectory)
{
    /// <summary>Reads <c>appsettings.json</c> in the application folder (optional) and creates the data folder.</summary>
    /// <exception cref="StartupException">The file can't be read, or the data folder can't be created.</exception>
    public static StartupSettings Load(string applicationFolder)
    {
        var settingsPath = Path.Combine(applicationFolder, "appsettings.json");
        IConfigurationRoot config;
        try
        {
            // The configuration reader would silently garble the umlauts of a path in a file that is not UTF-8.
            if (File.Exists(settingsPath)) JsonTextFile.Read(settingsPath);
            config = new ConfigurationBuilder()
                .SetBasePath(applicationFolder)
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
                .Build();
        }
        catch (NotUtf8Exception ex)
        {
            throw new StartupException(ex.Message, ex);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or FormatException)
        {
            // The reader wraps the mistake itself, with its line, in "failed to load".
            throw new StartupException(
                $"The settings file can't be read:\n{settingsPath}\n\n{ex.GetBaseException().Message}\n\n" +
                "Correct the file and start ItrqTool again.", ex);
        }

        var dataRoot = Folder(config["ItrqTool:WorkflowDataRoot"], @"%USERPROFILE%\Documents\ItrqTool");
        try
        {
            Directory.CreateDirectory(dataRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new StartupException(
                $"The folder for the results of the workflows can't be created:\n{dataRoot}\n\n{ex.Message}\n\n" +
                $"Check that its drive is available, or change \"WorkflowDataRoot\" in\n{settingsPath}\nand start ItrqTool again.", ex);
        }

        return new StartupSettings(
            Path.Combine(applicationFolder, "workflows"),
            dataRoot,
            Folder(config["ItrqTool:LogsDirectory"], @"%USERPROFILE%\Documents\ItrqTool\logs"));
    }

    private static string Folder(string? configured, string standard) =>
        Environment.ExpandEnvironmentVariables(string.IsNullOrWhiteSpace(configured) ? standard : configured);
}
