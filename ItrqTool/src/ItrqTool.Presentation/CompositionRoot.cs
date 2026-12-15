using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Infrastructure;
using ItrqTool.Infrastructure.Reporting;
using ItrqTool.Presentation.Logging;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.ViewModels;
using ItrqTool.Presentation.Views;
using ItrqTool.Tasks;
using ItrqTool.Tasks.WorksheetStructure;
using Serilog;

namespace ItrqTool.Presentation;

public static class CompositionRoot
{
    public static IServiceCollection AddItrqToolServices(
        this IServiceCollection services,
        string workflowsDirectoryPath,
        string workflowDataRoot)
    {
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddSerilog(Log.Logger, dispose: false);
        });

        services.AddSingleton<IFileDialogService, FileDialogService>();

        // JSON editor: one non-modal window (created on first use), one view model per window instance.
        services.AddSingleton<IEditableTextFileStore, TextFileStore>();
        services.AddTransient(sp => new JsonEditorViewModel(
            sp.GetRequiredService<IEditableTextFileStore>(),
            sp.GetRequiredService<IWorkflowLoader>(),
            sp.GetRequiredService<IFileDialogService>(),
            AppContext.BaseDirectory,
            () => new DispatcherCheckScheduler()));
        services.AddSingleton<Func<JsonEditorViewModel>>(sp => () => sp.GetRequiredService<JsonEditorViewModel>());
        services.AddSingleton<IJsonEditorService, JsonEditorWindowService>();

        services.AddSingleton<IUiLogSink>(_ =>
            new UiLogSink(System.Windows.Application.Current?.Dispatcher));
        services.AddSingleton<ILoggerProvider>(sp =>
            new UiLogSinkProvider(sp.GetRequiredService<IUiLogSink>()));

        services.AddSingleton<IExcelReader, ClosedXmlExcelReader>();
        services.AddSingleton<IExcelStructureReader, ClosedXmlExcelStructureReader>();
        services.AddSingleton<WorksheetStructureSchemaLoader>();
        services.AddSingleton<ISchemaVerificationStrategy, SchemaVerificationStrategyV1>();
        services.AddSingleton<IWorksheetStructureMediator>(sp =>
            new WorksheetStructureMediator(
                sp.GetRequiredService<IExcelStructureReader>(),
                sp.GetRequiredService<WorksheetStructureSchemaLoader>(),
                sp.GetServices<ISchemaVerificationStrategy>(),
                AppContext.BaseDirectory));
        services.AddSingleton<IExcelWriter, ClosedXmlExcelWriter>();
        services.AddSingleton<IHtmlReportWriter, HtmlQuestionDiffReportWriter>();
        services.AddSingleton<IHtmlGeneralDataDiffReportWriter, HtmlGeneralDataDiffReportWriter>();
        services.AddSingleton<IHtmlCellRangeDiffReportWriter, HtmlCellRangeDiffReportWriter>();
        services.AddSingleton<IHtmlIdentityCheckReportWriter, HtmlIdentityCheckReportWriter>();
        services.AddSingleton<ItrqTool.Domain.Validation.IFeedbackChecklistWriter,
            ItrqTool.Infrastructure.Excel.ClosedXmlFeedbackChecklistWriter>();
        services.AddSingleton<IExcelTemplateWriter,
            ItrqTool.Infrastructure.Excel.ClosedXmlTemplateWriter>();
        services.AddSingleton<IWorkflowLoader>(sp =>
            new JsonWorkflowLoader(
                workflowsDirectoryPath,
                workflowDataRoot,
                sp.GetRequiredService<ILogger<JsonWorkflowLoader>>()));

        services.Scan(scan => scan
            .FromAssemblyOf<IWorkflowTaskMarker>()
            .AddClasses(c => c.AssignableTo<IWorkflowTask>())
            .AsImplementedInterfaces()
            .WithTransientLifetime());

        services.AddSingleton<ITaskRegistry, DependencyInjectionTaskRegistry>();
        services.AddSingleton<WorkflowSessionFactory>(sp =>
            new WorkflowSessionFactory(
                workflowDataRoot,
                sp.GetRequiredService<ITaskRegistry>(),
                sp.GetRequiredService<ILogger<WorkflowSession>>()));

        services.AddSingleton(sp => new WorkflowListViewModel(
            sp.GetRequiredService<IWorkflowLoader>(),
            sp.GetRequiredService<IJsonEditorService>(),
            workflowsDirectoryPath));
        services.AddSingleton<WorkflowRunViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<MainWindow>();

        return services;
    }
}
