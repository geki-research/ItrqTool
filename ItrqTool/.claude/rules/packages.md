---
paths:
  - "**/*.csproj"
  - "Directory.Build.props"
  - "ItrqTool.slnx"
  - "src/ItrqTool.Infrastructure/**"
  - "tests/ItrqTool.Infrastructure.Tests/**"
---

# Packages and infrastructure: the exact NuGet packages allowed per project, and how to add an infrastructure capability.

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

## Technology stack — exact packages

| Concern | Package | Version | Project |
|---|---|---|---|
| Runtime | .NET | 10 | all |
| UI framework | WPF (built-in) | (built-in) | Presentation |
| MVVM | CommunityToolkit.Mvvm | 8.3.2 | Presentation |
| DI container | Microsoft.Extensions.DependencyInjection | 10.0.8 | Presentation |
| DI assembly scanning | Scrutor | 4.2.2 | Presentation |
| Configuration | Microsoft.Extensions.Configuration + Json | 10.0.8 | Presentation |
| Logging (file + UI) | Serilog + Serilog.Sinks.File + Serilog.Extensions.Logging | 4.0.0 / 6.0.0 / 8.0.0 | Presentation |
| Logging factory and DI integration | Microsoft.Extensions.Logging | 10.0.8 | Presentation |
| Logging abstraction | Microsoft.Extensions.Logging.Abstractions | 10.0.8 | Domain, Application, Tasks |
| Excel I/O | ClosedXML | 0.104.2 | Infrastructure only (Tasks.Tests for fixtures) |
| OPC/OOXML packaging (ClosedXML dependency) | System.IO.Packaging | 10.0.7 | Infrastructure (Tasks.Tests for fixtures) |
| OOXML SDK (LibreOffice load sanitization) | DocumentFormat.OpenXml | 3.1.1 | Infrastructure only (test fixtures use it through that reference) |
| Testing framework | xUnit | 2.9.2 | all test projects |
| Mocking | NSubstitute | 5.3.0 | Application.Tests, Tasks.Tests |
| Assertions | FluentAssertions | 6.12.2 | all test projects |
| Architecture tests | NetArchTest.Rules | 1.3.2 | Architecture.Tests |

Do not add NuGet packages not listed here without documenting the reason in this file.

### Adding a new infrastructure capability (e.g. CSV reading)
1. Define the interface in `ItrqTool.Domain`.
2. Implement it in `ItrqTool.Infrastructure` using whatever NuGet package is appropriate.
   Add the package only to `ItrqTool.Infrastructure`.
3. Register the implementation in the composition root.
4. Add the package to the technology stack table in this file, and document the interface in
   `.claude/rules/domain.md`.
