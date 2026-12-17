using FluentAssertions;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

public sealed class GdV02ConfigTests
{
    private static GdV02Config MakeConfig(
        string questionNumber = "C",
        string text = "D",
        string guidance = "E",
        string requestedType = "F",
        string previousAnswer = "G",
        string answer = "H",
        string requestedExplanation = "I",
        string previousExplanation = "J",
        string currentExplanation = "K",
        string materialChange = "L",
        string howExplanation = "M",
        string providedBy = "P",
        string xrefId = "R",
        string sheetName = "General Data",
        IReadOnlyList<GdSectionSpec>? sections = null,
        double deviationThreshold = 0.25,
        IReadOnlyList<string>? triggers = null,
        double deviationMinimumValue = 0)
        => new()
        {
            QuestionNumberColumn = questionNumber,
            TextColumn = text,
            GuidanceColumn = guidance,
            RequestedTypeColumn = requestedType,
            PreviousAnswerColumn = previousAnswer,
            AnswerColumn = answer,
            RequestedExplanationColumn = requestedExplanation,
            PreviousExplanationColumn = previousExplanation,
            CurrentExplanationColumn = currentExplanation,
            MaterialChangeColumn = materialChange,
            HowExplanationColumn = howExplanation,
            ProvidedByColumn = providedBy,
            XrefIdColumn = xrefId,
            SheetName = sheetName,
            Sections = sections ?? [new GdSectionSpec(3, 4, 9, "G-CO", false)],
            DeviationThreshold = deviationThreshold,
            MaterialChangeExplanationTriggers = triggers ?? ["Yes"],
            DeviationMinimumValue = deviationMinimumValue,
        };

    [Fact]
    public void Validate_ValidConfig_ReturnsNoErrors()
    {
        MakeConfig().Validate().Should().BeEmpty();
    }

    [Fact]
    public void Validate_NegativeDeviationMinimumValue_ReturnsError() =>
        MakeConfig(deviationMinimumValue: -1).Validate().Should().ContainSingle()
            .Which.Should().Be("DeviationMinimumValue must be >= 0.");

    [Fact]
    public void Validate_DeviationMinimumValue_ZeroAndPositive_AreAllowed()
    {
        MakeConfig(deviationMinimumValue: 0).Validate().Should().BeEmpty();
        MakeConfig(deviationMinimumValue: 10).Validate().Should().BeEmpty();
    }

    [Fact]
    public void Validate_BlankColumnLetter_ReturnsError()
    {
        var errors = MakeConfig(text: "").Validate();
        errors.Should().ContainSingle()
            .Which.Should().Be("TextColumn must not be empty.");
    }

    [Fact]
    public void Validate_NonLetterColumn_ReturnsError()
    {
        var errors = MakeConfig(answer: "H1").Validate();
        errors.Should().ContainSingle()
            .Which.Should().Be("AnswerColumn must be a valid column letter (e.g. 'A', 'AA').");
    }

    [Fact]
    public void Validate_BlankSheetName_ReturnsError()
    {
        var errors = MakeConfig(sheetName: "").Validate();
        errors.Should().ContainSingle()
            .Which.Should().Be("SheetName must not be empty.");
    }

    [Fact]
    public void Validate_DuplicateColumnLetters_ReturnsError()
    {
        // Guidance reuses the text column letter D.
        var errors = MakeConfig(guidance: "D").Validate();
        errors.Should().Contain("Column letters must be distinct.");
    }

    [Fact]
    public void Validate_EmptySections_ReturnsError()
    {
        var errors = MakeConfig(sections: []).Validate();
        errors.Should().ContainSingle()
            .Which.Should().Be("Sections must not be empty.");
    }

    [Fact]
    public void Validate_FirstDataRowNotAfterHeaderRow_ReturnsError()
    {
        var errors = MakeConfig(sections: [new GdSectionSpec(4, 4, 9, "G-CO", false)]).Validate();
        errors.Should().ContainSingle()
            .Which.Should().Contain("firstDataRow (4) must be greater than headerRow (4)");
    }

    [Fact]
    public void Validate_LastDataRowBeforeFirstDataRow_ReturnsError()
    {
        var errors = MakeConfig(sections: [new GdSectionSpec(3, 8, 4, "G-CO", false)]).Validate();
        errors.Should().ContainSingle()
            .Which.Should().Contain("lastDataRow (4) must not be less than firstDataRow (8)");
    }

    [Fact]
    public void Validate_BlankExpectedName_ReturnsError()
    {
        var errors = MakeConfig(sections: [new GdSectionSpec(3, 4, 9, "   ", false)]).Validate();
        errors.Should().ContainSingle()
            .Which.Should().Contain("expectedName must not be empty");
    }

    [Fact]
    public void Validate_DuplicateHeaderRows_ReturnsError()
    {
        var errors = MakeConfig(sections:
        [
            new GdSectionSpec(3, 4, 9, "G-CO", false),
            new GdSectionSpec(3, 10, 12, "G-ST", true),
        ]).Validate();
        errors.Should().Contain("Section header rows must be distinct.");
    }

    [Fact]
    public void Validate_MultipleValidSections_ReturnsNoErrors()
    {
        MakeConfig(sections:
        [
            new GdSectionSpec(3, 4, 9, "G-CO", false),
            new GdSectionSpec(10, 11, 43, "G-ST", true),
        ]).Validate().Should().BeEmpty();
    }

    [Fact]
    public void Validate_NegativeDeviationThreshold_ReturnsError()
    {
        var errors = MakeConfig(deviationThreshold: -0.1).Validate();
        errors.Should().ContainSingle()
            .Which.Should().Be("DeviationThreshold must be >= 0.");
    }

    [Fact]
    public void Validate_ZeroDeviationThreshold_IsAllowed()
    {
        MakeConfig(deviationThreshold: 0).Validate().Should().BeEmpty();
    }

    [Fact]
    public void Validate_BlankHowExplanationColumn_ReturnsError()
    {
        var errors = MakeConfig(howExplanation: "").Validate();
        errors.Should().ContainSingle()
            .Which.Should().Be("HowExplanationColumn must not be empty.");
    }

    [Fact]
    public void ValidateForValidation_ValidConfigWithTriggers_ReturnsNoErrors()
    {
        MakeConfig().ValidateForValidation().Should().BeEmpty();
    }

    [Fact]
    public void ValidateForValidation_EmptyTriggers_ReturnsError()
    {
        var errors = MakeConfig(triggers: []).ValidateForValidation();
        errors.Should().ContainSingle()
            .Which.Should().Be("MaterialChangeExplanationTriggers must not be empty.");
    }

    [Fact]
    public void ValidateForValidation_NullTriggers_ReturnsErrorInsteadOfThrowing()
    {
        // An explicit JSON null deserializes to a null list; it must fail validation, not throw.
        var config = new GdV02Config
        {
            QuestionNumberColumn = "C", TextColumn = "D", GuidanceColumn = "E", RequestedTypeColumn = "F",
            PreviousAnswerColumn = "G", AnswerColumn = "H", RequestedExplanationColumn = "I",
            PreviousExplanationColumn = "J", CurrentExplanationColumn = "K", MaterialChangeColumn = "L",
            HowExplanationColumn = "M", ProvidedByColumn = "P", XrefIdColumn = "R", SheetName = "General Data",
            Sections = [new GdSectionSpec(3, 4, 9, "G-CO", false)],
            MaterialChangeExplanationTriggers = null!,
        };
        config.ValidateForValidation().Should().ContainSingle()
            .Which.Should().Be("MaterialChangeExplanationTriggers must not be empty.");
    }

    [Fact]
    public void Load_JsonWithoutTriggersKey_PassesValidate_InjectContractUnchanged()
    {
        // The pre-C1 shape of gd-v02-validation-config.json, as GD inject loads it.
        const string json = """
            {
              "QuestionNumberColumn": "C", "TextColumn": "D", "GuidanceColumn": "E", "RequestedTypeColumn": "F",
              "PreviousAnswerColumn": "G", "AnswerColumn": "H", "RequestedExplanationColumn": "I",
              "PreviousExplanationColumn": "J", "CurrentExplanationColumn": "K", "MaterialChangeColumn": "L",
              "HowExplanationColumn": "M", "ProvidedByColumn": "P", "XrefIdColumn": "R",
              "SheetName": "General Data",
              "Sections": [ { "HeaderRow": 3, "FirstDataRow": 4, "LastDataRow": 9, "ExpectedName": "G-CO", "MaterialChangeRequired": false } ],
              "DeviationThreshold": 0.25, "SeverityOverrides": {}
            }
            """;

        var config = ConfigLoader.Load<GdV02Config>(json, c => c.Validate());

        config.MaterialChangeExplanationTriggers.Should().BeEmpty();
    }

    [Fact]
    public void Validate_EmptyTriggers_IsAllowed_InjectContractUnchanged()
    {
        // GD inject loads this config through Validate(); the triggers are a validation-only rule.
        MakeConfig(triggers: []).Validate().Should().BeEmpty();
    }
}
